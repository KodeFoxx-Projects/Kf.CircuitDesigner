using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Units;

namespace Kf.CircuitDesigner.Services.Simulation;

/// <summary>
/// Unified single-clock (1/120 s) simulation session engine powering BOTH:
/// - Hotlap Lab (single car + best-lap ghost + live factual telemetry + sector splits)
/// - Dedicated Multi-Car Race Mode (2–8 cars + tactical passing AI + OBB contact + timing tower + incident feed)
/// </summary>
public sealed class RaceSessionEngine : ISimulationSessionService
{
    private sealed class CarAgent
    {
        public required RaceCarEntry Entry { get; set; }
        public required VehicleProfile Profile { get; init; }
        public required PlannedTrajectory BaselineTrajectory { get; set; }
        public required PlannedTrajectory Trajectory { get; set; }
        public required VehiclePhysicsBody Body { get; init; }

        public TacticalState TacticalState = TacticalState.Follow;
        public double LastSMeters;
        public double TotalDistanceMeters;
        public int CompletedLaps;
        public double CurrentLapStartTimeSec;
        public double? LastLapTimeSec;
        public double? BestLapTimeSec;
        public int CurrentSector = 1;
        public double CurrentSectorStartTimeSec;
        public double?[] SectorTimes = [null, null, null];
        public double?[] BestSectorTimes = [null, null, null];
        public bool Finished;
        public double FinishTimeSec;

        // Cleanliness & circumstance tracking for Levels 1–3 empirical trajectory learning
        public bool HadOffTrackThisLap;
        public bool HadCollisionThisLap;
        public bool HadTrafficThisLap;
        public double TyreConditionSum;
        public int TyreConditionTicks;
        public TrackSide? ActivePassSide;
        public double ActivePassS;
        public double ActivePassLateralOffset;
        public double ActivePassSpeedMps;
        public bool ActivePassClean = true;

        // Telemetry capture (primary car always, all cars when auto-learn is enabled)
        public readonly List<TelemetryPoint> CurrentLapSamples = [];
        public double LastTelemetryS = -100;
        public double LapPeakSpeedMps;
        public double LapPeakLatG;
        public double LapPeakBrakeG;
    }

    private readonly SimulationClock _clock = new();
    private CompiledTrack? _track;
    private readonly List<CarAgent> _cars = [];
    private readonly List<RaceIncidentEvent> _events = [];
    private readonly List<RecordedLap> _completedLaps = [];
    private IReadOnlyList<RecordedBrakingZone> _latestBrakingZones = [];
    private readonly double?[] _overallBestSectors = [null, null, null];
    private RecordedLap? _bestLap;
    private bool _isRaceMode;
    private HotlapProgramMode _programMode = HotlapProgramMode.QualifyingPush;
    private int _targetLaps = 5;
    private int _sessionSeed = 104729;
    private TrackSurfaceCondition _surfaceCondition = TrackSurfaceCondition.Dry;
    private bool _autoLearn = true;
    private readonly Dictionary<string, LearnedTrajectoryProfile> _learnedProfiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dirtyLearnedKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _lastLearningStatus = "Ready — clean 120 Hz laps will refine the racing line.";
    private string? _followedCarId;
    private double _lastContactEventSimTime = -10.0;

    public void StartHotlap(
        CompiledTrack track,
        VehicleProfile vehicle,
        PlannedTrajectory trajectory,
        DriverStrategy strategy,
        string primaryHex,
        string secondaryHex,
        bool rollingStart = true,
        HotlapProgramMode programMode = HotlapProgramMode.QualifyingPush,
        int targetLaps = 3,
        DriverProfile? driver = null,
        int sessionSeed = 104729,
        TrackSurfaceCondition surfaceCondition = TrackSurfaceCondition.Dry,
        bool autoLearn = true,
        IReadOnlyList<LearnedTrajectoryProfile>? learnedProfiles = null)
    {
        _track = track;
        _isRaceMode = false;
        _programMode = programMode;
        _targetLaps = Math.Clamp(targetLaps, 1, 50);
        _sessionSeed = sessionSeed;
        _surfaceCondition = surfaceCondition;
        _autoLearn = autoLearn;
        LoadLearnedProfiles(learnedProfiles);
        _cars.Clear();
        _events.Clear();
        _completedLaps.Clear();
        _latestBrakingZones = [];
        Array.Clear(_overallBestSectors);
        _bestLap = null;
        _clock.Reset();

        var resolvedDriver = (driver ?? DriverProfileCatalog.DefaultPredictable).Normalized();

        // Program mode adjusts pace discipline honestly (never inflating grip > 1.0)
        var paceFactor = programMode switch
        {
            HotlapProgramMode.Reconnaissance => 0.92,
            HotlapProgramMode.LongRun => 0.975,
            _ => 1.00
        };

        var entry = new RaceCarEntry(
            CarId: "hotlap-player",
            Code: resolvedDriver.Code,
            DisplayName: resolvedDriver.Name,
            VehicleProfileId: vehicle.Id,
            PrimaryHex: primaryHex,
            SecondaryHex: secondaryHex,
            Strategy: strategy,
            PaceFactor: paceFactor,
            GridSlot: 1,
            Driver: resolvedDriver);

        var startS = rollingStart ? Math.Max(0.0, track.LengthMeters - 12.0) : 0.0;
        var initialTraj = SelectTrajectoryForContext(track, vehicle.Id, trajectory, _surfaceCondition, hadTraffic: false, tyreCondition: 1.0);
        var agent = CreateAgentOnTrack(track, entry, vehicle, trajectory, initialTraj, startS, lateralOffsetOverride: null, rollingStart);
        agent.TotalDistanceMeters = rollingStart ? -12.0 : 0.0;
        _cars.Add(agent);
        _followedCarId = entry.CarId;
        var condTag = _surfaceCondition == TrackSurfaceCondition.Dry ? "Dry" : _surfaceCondition.ToString();
        AddEvent(entry.Code, $"Started {programMode} ({condTag}) with {resolvedDriver.Name} ({_targetLaps}L, Learn={(_autoLearn ? "ON" : "OFF")}).", "info");
        _clock.Play();
    }

    public void UpdateHotlapLiveMode(
        HotlapProgramMode programMode,
        DriverStrategy strategy,
        PlannedTrajectory trajectory,
        int targetLaps,
        DriverProfile? driver = null,
        TrackSurfaceCondition? surfaceCondition = null,
        bool? autoLearn = null)
    {
        if (_isRaceMode || _cars.Count == 0) return;

        _programMode = programMode;
        _targetLaps = Math.Clamp(targetLaps, 1, 50);
        if (surfaceCondition.HasValue) _surfaceCondition = surfaceCondition.Value;
        if (autoLearn.HasValue) _autoLearn = autoLearn.Value;

        var paceFactor = programMode switch
        {
            HotlapProgramMode.Reconnaissance => 0.92,
            HotlapProgramMode.LongRun => 0.975,
            _ => 1.00
        };

        var agent = _cars[0];
        var nextDriver = (driver ?? agent.Entry.Driver ?? DriverProfileCatalog.DefaultPredictable).Normalized();
        agent.Entry = agent.Entry with
        {
            Code = nextDriver.Code,
            DisplayName = nextDriver.Name,
            Strategy = strategy,
            PaceFactor = paceFactor,
            Driver = nextDriver
        };
        if (trajectory.Objective != RacingLineObjective.EmpiricalLearned)
            agent.BaselineTrajectory = trajectory;
        agent.Trajectory = _track is not null
            ? SelectTrajectoryForContext(_track, agent.Profile.Id, trajectory, _surfaceCondition, hadTraffic: false, tyreCondition: 1.0)
            : trajectory;
        if (agent.CompletedLaps < _targetLaps)
            agent.Finished = false;

        AddEvent(agent.Entry.Code, $"Switched live to {programMode} · {_surfaceCondition} · {nextDriver.Name} ({strategy}, {_targetLaps}L).", "info");
    }

    public void StartRace(
        CompiledTrack track,
        RaceConfiguration configuration,
        IReadOnlyDictionary<string, VehicleProfile> profilesById,
        IReadOnlyDictionary<string, PlannedTrajectory> trajectoriesByCarId,
        TrackSurfaceCondition surfaceCondition = TrackSurfaceCondition.Dry,
        bool autoLearn = true,
        IReadOnlyList<LearnedTrajectoryProfile>? learnedProfiles = null)
    {
        _track = track;
        _isRaceMode = true;
        _targetLaps = Math.Clamp(configuration.TargetLaps, 1, 50);
        _surfaceCondition = surfaceCondition;
        _autoLearn = autoLearn;
        LoadLearnedProfiles(learnedProfiles);
        _cars.Clear();
        _events.Clear();
        _completedLaps.Clear();
        Array.Clear(_overallBestSectors);
        _bestLap = null;
        _clock.Reset();
        _lastContactEventSimTime = -10.0;

        var totalL = Math.Max(100.0, track.LengthMeters);
        var ordered = configuration.Cars.OrderBy(c => c.GridSlot).Take(8).ToList();

        for (var i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            if (!profilesById.TryGetValue(entry.VehicleProfileId, out var profile))
                continue;
            if (!trajectoriesByCarId.TryGetValue(entry.CarId, out var traj))
                continue;

            // Classic FIA staggered 2x2 starting grid behind Start/Finish line (8 m longitudinal stagger)
            var backMeters = 10.0 + i * 8.5;
            var startS = ((totalL - backMeters) % totalL + totalL) % totalL;
            var rowSide = (i % 2 == 0) ? 1.0 : -1.0;
            var latOffset = rowSide * 2.2;

            var activeTraj = SelectTrajectoryForContext(track, profile.Id, traj, _surfaceCondition, hadTraffic: false, tyreCondition: 1.0);
            var agent = CreateAgentOnTrack(track, entry, profile, traj, activeTraj, startS, latOffset, configuration.RollingStart);
            agent.TotalDistanceMeters = -backMeters;
            _cars.Add(agent);
        }

        _followedCarId = _cars.FirstOrDefault()?.Entry.CarId;
        AddEvent("RACE", $"{_cars.Count}-car grid lined up ({_surfaceCondition}, {(configuration.RollingStart ? "Rolling" : "Standing")} start, {_targetLaps} laps).", "info");
        _clock.Play();
    }

    public void Play() => _clock.Play();
    public void Pause() => _clock.Pause();
    public void SetPlaybackRate(double rate) => _clock.SetPlaybackRate(rate);
    public void SetFollowedCar(string? carId) => _followedCarId = carId;

    public void StepSingleTick()
    {
        if (_track is null || _cars.Count == 0) return;
        _clock.StepOnce();
        StepPhysicsTick(SimulationClock.FixedDtSeconds);
    }

    public SimulationSessionSnapshot AdvanceWallClock(double wallDeltaSeconds)
    {
        if (_track is null || _cars.Count == 0)
            return GetSnapshot();

        var steps = _clock.ConsumeFixedSteps(wallDeltaSeconds, maxStepsPerUpdate: 32);
        for (var i = 0; i < steps; i++)
        {
            StepPhysicsTick(SimulationClock.FixedDtSeconds);
        }

        return GetSnapshot();
    }

    private void StepPhysicsTick(double dt)
    {
        if (_track is null) return;
        var track = _track;
        var totalL = Math.Max(1.0, track.LengthMeters);
        var simTime = _clock.SimulationTimeSeconds;

        // 1. Build road context for all cars once per tick (for multi-car tactical planner)
        CarRoadContext[]? contexts = null;
        if (_isRaceMode && _cars.Count > 1)
        {
            contexts = new CarRoadContext[_cars.Count];
            for (var i = 0; i < _cars.Count; i++)
            {
                var c = _cars[i];
                var proj = TrackSurfaceSampler.Project(track, new Core.Shared.Math.Vec2(c.Body.X, c.Body.Y), c.Body.LastTrackSampleIndex);
                c.Body.LastTrackSampleIndex = proj.SampleIndex;
                var plan = PathFollowingDriver.SampleTrajectoryAt(c.Trajectory, proj.SMeters, totalL);
                var drv = c.Entry.Driver ?? DriverProfileCatalog.DefaultPredictable;
                contexts[i] = new CarRoadContext(
                    c.Entry.CarId,
                    c.Entry.Code,
                    proj.SMeters,
                    proj.LateralOffsetMeters,
                    c.Body.Vx,
                    c.Profile.BodyWidthMeters,
                    c.Profile.BodyLengthMeters,
                    plan.LateralOffsetMeters,
                    c.TacticalState,
                    Brake: c.Body.Brake,
                    Aggression: drv.Aggression);
            }
        }

        // 2. Compute driver actuators & advance 120 Hz 3-DOF dynamics for every car
        for (var i = 0; i < _cars.Count; i++)
        {
            var c = _cars[i];
            var tacticalShift = 0.0;
            double? speedCap = null;

            if (c.Finished)
            {
                // Cool-down lap speed cap after chequered flag
                speedCap = 24.0;
                c.TacticalState = TacticalState.Follow;
            }
            else if (contexts is not null)
            {
                var passingArcs = GetPassingArcsForVehicle(track.GeometryHash, c.Profile.Id);
                var prevState = c.TacticalState;
                var decision = TacticalRacePlanner.Evaluate(contexts[i], contexts, track, totalL, passingArcs);
                tacticalShift = decision.LateralShiftMeters;
                speedCap = decision.SpeedCapMps;
                c.TacticalState = decision.State;

                if (decision.State is TacticalState.PassLeft or TacticalState.PassRight or TacticalState.SideBySide or TacticalState.Defend or TacticalState.Abort)
                    c.HadTrafficThisLap = true;

                // Level 3: Track active passing attempts and validate clean overtakes!
                if (decision.State is TacticalState.PassLeft or TacticalState.PassRight)
                {
                    var side = decision.State == TacticalState.PassLeft ? TrackSide.Left : TrackSide.Right;
                    if (c.ActivePassSide != side)
                    {
                        c.ActivePassSide = side;
                        c.ActivePassS = contexts[i].SMeters;
                        c.ActivePassLateralOffset = contexts[i].LateralOffsetMeters;
                        c.ActivePassSpeedMps = c.Body.Vx;
                        c.ActivePassClean = true;
                    }
                    else
                    {
                        c.ActivePassSpeedMps = Math.Max(c.ActivePassSpeedMps, c.Body.Vx);
                        if (c.Body.DominantSurface is SurfaceMaterial.Grass or SurfaceMaterial.Gravel)
                            c.ActivePassClean = false;
                    }
                }
                else if (c.ActivePassSide.HasValue && prevState is TacticalState.PassLeft or TacticalState.PassRight or TacticalState.SideBySide && decision.State == TacticalState.Follow)
                {
                    if (_autoLearn && c.ActivePassClean && !c.HadCollisionThisLap)
                        RecordCleanRacePass(track, c);
                    c.ActivePassSide = null;
                }

                if (!string.IsNullOrEmpty(decision.EventMessage))
                {
                    var sev = decision.State == TacticalState.Abort ? "warn" : "info";
                    AddEvent(c.Entry.Code, decision.EventMessage, sev);
                }
            }

            var drvProfile = c.Entry.Driver ?? DriverProfileCatalog.DefaultPredictable;
            var tyreCond = DriverTraitEvaluator.ComputeTyreCondition(drvProfile, _programMode, _isRaceMode, c.CompletedLaps);
            c.TyreConditionSum += tyreCond;
            c.TyreConditionTicks++;

            // Level 3: Dynamically select the circumstance-matched trajectory (Dry Quali vs Worn Tyres vs Wet)
            var activeTraj = SelectTrajectoryForContext(track, c.Profile.Id, c.Trajectory, _surfaceCondition, hadTraffic: false, tyreCondition: tyreCond);

            var variation = DriverTraitEvaluator.EvaluateCornerVariation(
                drvProfile,
                track,
                c.LastSMeters,
                c.CompletedLaps + 1,
                c.Entry.GridSlot,
                _sessionSeed);

            // Level 2: When Auto-Learn is ON for a 0%-variability benchmark driver in Hotlap Lab, run structured legal exploration on Laps 2+
            if (!_isRaceMode && _autoLearn && drvProfile.Variability <= 0.02 && c.CompletedLaps >= 1)
            {
                variation = TrajectoryLearningEngine.ComputeAutoLearnExploration(track, c.LastSMeters, c.CompletedLaps + 1, _sessionSeed);
            }

            var inputs = PathFollowingDriver.ComputeInputs(
                c.Body,
                c.Profile,
                track,
                activeTraj,
                c.Entry.Strategy,
                c.Entry.PaceFactor,
                tacticalShift,
                speedCap,
                drvProfile,
                tyreCond,
                variation,
                _surfaceCondition);

            DynamicBicycleModel.Step(c.Body, c.Profile, track, inputs, dt, tyreCond, _surfaceCondition);

            if (c.Body.DominantSurface is SurfaceMaterial.Grass or SurfaceMaterial.Gravel)
            {
                c.HadOffTrackThisLap = true;
                c.ActivePassClean = false;
            }
        }

        // 3. Multi-car OBB contact resolution (no car ever passes through another car)
        if (_isRaceMode && _cars.Count > 1)
        {
            for (var i = 0; i < _cars.Count; i++)
            {
                for (var j = i + 1; j < _cars.Count; j++)
                {
                    var contact = VehicleContactResolver.ResolvePair(
                        _cars[i].Body, _cars[i].Profile,
                        _cars[j].Body, _cars[j].Profile);

                    if (contact.Collided && contact.ImpulseMagnitude > 120.0)
                    {
                        _cars[i].HadCollisionThisLap = true;
                        _cars[j].HadCollisionThisLap = true;
                        _cars[i].ActivePassClean = false;
                        _cars[j].ActivePassClean = false;
                    }

                    if (contact.Collided && contact.ImpulseMagnitude > 350.0 && simTime - _lastContactEventSimTime > 1.5)
                    {
                        _lastContactEventSimTime = simTime;
                        AddEvent(_cars[i].Entry.Code, $"Wheel-to-wheel contact with {_cars[j].Entry.Code}.", "warn");
                    }
                }
            }
        }

        // 4. Update lap/sector timing & factual telemetry recording
        var s1End = track.SectorZones.Count >= 1 ? track.SectorZones[0].EndSMeters : totalL / 3.0;
        var s2End = track.SectorZones.Count >= 2 ? track.SectorZones[1].EndSMeters : totalL * (2.0 / 3.0);

        for (var i = 0; i < _cars.Count; i++)
        {
            var c = _cars[i];
            var proj = TrackSurfaceSampler.Project(track, new Core.Shared.Math.Vec2(c.Body.X, c.Body.Y), c.Body.LastTrackSampleIndex);
            c.Body.LastTrackSampleIndex = proj.SampleIndex;

            var deltaS = proj.SMeters - c.LastSMeters;
            if (deltaS < -totalL * 0.5)
            {
                // Crossed Start/Finish forward!
                deltaS += totalL;
                if (c.TotalDistanceMeters > totalL * 0.45)
                {
                    var lapTime = simTime - c.CurrentLapStartTimeSec;
                    var s3Time = simTime - c.CurrentSectorStartTimeSec;
                    c.SectorTimes[2] = s3Time;
                    RecordSectorBest(c, 2, s3Time);
                    c.CompletedLaps++;
                    c.LastLapTimeSec = lapTime;
                    if (!c.BestLapTimeSec.HasValue || lapTime < c.BestLapTimeSec.Value)
                        c.BestLapTimeSec = lapTime;

                    var avgTyreCond = c.TyreConditionTicks > 0 ? c.TyreConditionSum / c.TyreConditionTicks : 1.0;
                    var isClean = !c.HadOffTrackThisLap && !c.HadCollisionThisLap;
                    var rejection = c.HadCollisionThisLap ? "wheel-to-wheel contact"
                        : c.HadOffTrackThisLap ? "off-track excursion"
                        : null;

                    RecordedLap? completedLap = null;
                    if (c.CurrentLapSamples.Count >= 10)
                    {
                        var lapSamples = c.CurrentLapSamples.ToArray();
                        var brakingZones = (!_isRaceMode && i == 0)
                            ? BrakingZoneAnalyzer.Analyze(track, lapSamples)
                            : null;
                        if (brakingZones is not null)
                            _latestBrakingZones = brakingZones;

                        completedLap = new RecordedLap(
                            LapNumber: c.CompletedLaps,
                            LapTimeSeconds: lapTime,
                            SectorTimesSeconds: [c.SectorTimes[0] ?? 0, c.SectorTimes[1] ?? 0, c.SectorTimes[2] ?? 0],
                            PeakSpeedMps: c.LapPeakSpeedMps,
                            PeakLateralG: c.LapPeakLatG,
                            PeakBrakingG: c.LapPeakBrakeG,
                            Samples: lapSamples,
                            BrakingZones: brakingZones,
                            IsCleanLap: isClean,
                            HadOffTrack: c.HadOffTrackThisLap,
                            HadCollision: c.HadCollisionThisLap,
                            HadTraffic: c.HadTrafficThisLap,
                            AverageTyreCondition: avgTyreCond,
                            SurfaceCondition: _surfaceCondition,
                            DriverName: c.Entry.DisplayName,
                            RejectionReason: rejection);
                    }

                    if (!_isRaceMode && i == 0 && completedLap is not null)
                    {
                        _completedLaps.Add(completedLap);
                        if (_completedLaps.Count > 25) _completedLaps.RemoveAt(0);
                        if (_bestLap is null || (completedLap.IsCleanLap && completedLap.LapTimeSeconds < _bestLap.LapTimeSeconds) || (!_bestLap.IsCleanLap && completedLap.LapTimeSeconds < _bestLap.LapTimeSeconds))
                            _bestLap = completedLap;

                        var cleanTag = completedLap.IsCleanLap ? "clean" : $"unclean: {rejection}";
                        AddEvent(c.Entry.Code, $"Lap {c.CompletedLaps}: {FormatTime(lapTime)} ({cleanTag}) · {completedLap.BrakingZones?.Count ?? 0} braking zones.", completedLap.IsCleanLap ? "success" : "warn");

                        if (c.CompletedLaps >= _targetLaps && !c.Finished)
                        {
                            c.Finished = true;
                            c.FinishTimeSec = simTime;
                            AddEvent(c.Entry.Code, $"{_programMode} stint complete ({_targetLaps} laps). Best: {FormatTime(_bestLap.LapTimeSeconds)}.", "info");
                        }
                    }

                    // Levels 1, 2 & 3 Closed-Loop Empirical Trajectory Learning (Hotlap Lab AND Race Mode!)
                    if (_autoLearn && completedLap is not null)
                    {
                        ProcessLapForLearning(track, c, completedLap);
                    }

                    if (_isRaceMode && !c.Finished && c.CompletedLaps >= _targetLaps)
                    {
                        c.Finished = true;
                        c.FinishTimeSec = simTime;
                        var finishedCount = _cars.Count(x => x.Finished);
                        AddEvent(c.Entry.Code, $"Chequered flag P{finishedCount} ({FormatTime(simTime)}).", "success");
                    }

                    c.CurrentLapStartTimeSec = simTime;
                    c.CurrentSector = 1;
                    c.CurrentSectorStartTimeSec = simTime;
                    c.CurrentLapSamples.Clear();
                    c.LastTelemetryS = -100;
                    c.LapPeakSpeedMps = 0;
                    c.LapPeakLatG = 0;
                    c.LapPeakBrakeG = 0;
                    c.HadOffTrackThisLap = false;
                    c.HadCollisionThisLap = false;
                    c.HadTrafficThisLap = false;
                    c.TyreConditionSum = 0;
                    c.TyreConditionTicks = 0;
                }
                else
                {
                    // Initial rolling/grid crossing of Start/Finish starts Lap 1 cleanly
                    c.CurrentLapStartTimeSec = simTime;
                    c.CurrentSector = 1;
                    c.CurrentSectorStartTimeSec = simTime;
                    c.CurrentLapSamples.Clear();
                    c.LastTelemetryS = -100;
                    c.HadOffTrackThisLap = false;
                    c.HadCollisionThisLap = false;
                    c.HadTrafficThisLap = false;
                    c.TyreConditionSum = 0;
                    c.TyreConditionTicks = 0;
                }
            }
            else if (deltaS > totalL * 0.5)
            {
                deltaS -= totalL;
            }

            c.TotalDistanceMeters += deltaS;
            c.LastSMeters = proj.SMeters;

            // Sector 1 -> 2 and 2 -> 3 transitions
            if (c.CurrentSector == 1 && proj.SMeters >= s1End && proj.SMeters < s2End)
            {
                var s1Time = simTime - c.CurrentSectorStartTimeSec;
                c.SectorTimes[0] = s1Time;
                c.SectorTimes[1] = null;
                c.SectorTimes[2] = null;
                RecordSectorBest(c, 0, s1Time);
                c.CurrentSector = 2;
                c.CurrentSectorStartTimeSec = simTime;
            }
            else if (c.CurrentSector == 2 && proj.SMeters >= s2End)
            {
                var s2Time = simTime - c.CurrentSectorStartTimeSec;
                c.SectorTimes[1] = s2Time;
                RecordSectorBest(c, 1, s2Time);
                c.CurrentSector = 3;
                c.CurrentSectorStartTimeSec = simTime;
            }

            // Record distance-spaced factual telemetry points (~6 m spacing) for Hotlap Lab & Empirical Learning!
            if (((!_isRaceMode && i == 0) || _autoLearn) && c.TotalDistanceMeters >= 0.0)
            {
                var g0 = UnitConversions.StandardGravityMps2;
                var latG = Math.Abs(c.Body.MeasuredAyMps2) / g0;
                var brkG = c.Body.MeasuredAxMps2 < 0 ? -c.Body.MeasuredAxMps2 / g0 : 0.0;
                if (c.Body.Vx > c.LapPeakSpeedMps) c.LapPeakSpeedMps = c.Body.Vx;
                if (latG > c.LapPeakLatG) c.LapPeakLatG = latG;
                if (brkG > c.LapPeakBrakeG) c.LapPeakBrakeG = brkG;

                if (proj.SMeters - c.LastTelemetryS >= 6.0 || c.CurrentLapSamples.Count == 0)
                {
                    c.LastTelemetryS = proj.SMeters;
                    var slipAngle = Math.Atan2(c.Body.Vy, Math.Max(2.0, c.Body.Vx));
                    c.CurrentLapSamples.Add(new TelemetryPoint(
                        SMeters: proj.SMeters,
                        LapTimeSec: simTime - c.CurrentLapStartTimeSec,
                        SpeedMps: c.Body.Vx,
                        Throttle: c.Body.Throttle,
                        Brake: c.Body.Brake,
                        AxMps2: c.Body.MeasuredAxMps2,
                        AyMps2: c.Body.MeasuredAyMps2,
                        TyreUtilization: c.Body.TyreUtilization,
                        LateralOffsetMeters: proj.LateralOffsetMeters,
                        Gear: c.Body.Gear,
                        EngineRpm: c.Body.EngineRpm,
                        X: c.Body.X,
                        Y: c.Body.Y,
                        HeadingRadians: c.Body.HeadingRad,
                        SteerRadians: c.Body.SteerRad,
                        SlipAngleRad: slipAngle,
                        Surface: c.Body.DominantSurface));
                }
            }
        }
    }

    public SimulationSessionSnapshot GetSnapshot()
    {
        var simTime = _clock.SimulationTimeSeconds;
        var g0 = UnitConversions.StandardGravityMps2;

        // Order race standings by finished time first, then total distance covered
        var ranked = _cars
            .OrderByDescending(c => c.Finished)
            .ThenBy(c => c.Finished ? c.FinishTimeSec : double.MaxValue)
            .ThenByDescending(c => c.TotalDistanceMeters)
            .ToList();

        var leaderDist = ranked.Count > 0 ? ranked[0].TotalDistanceMeters : 0.0;
        var leaderSpeed = ranked.Count > 0 ? Math.Max(15.0, ranked[0].Body.Vx) : 30.0;

        var snapshots = new List<CarFrameSnapshot>(ranked.Count);
        for (var pos = 0; pos < ranked.Count; pos++)
        {
            var c = ranked[pos];
            var gapSec = pos == 0
                ? 0.0
                : c.Finished && ranked[0].Finished
                    ? Math.Max(0.0, c.FinishTimeSec - ranked[0].FinishTimeSec)
                    : Math.Max(0.0, (leaderDist - c.TotalDistanceMeters) / Math.Max(12.0, 0.5 * (leaderSpeed + c.Body.Vx)));

            var proj = _track is not null
                ? TrackSurfaceSampler.Project(_track, new Core.Shared.Math.Vec2(c.Body.X, c.Body.Y), c.Body.LastTrackSampleIndex)
                : default;

            var (driverPhase, driverDecision) = DescribeDriverDecision(c, _track, _isRaceMode, _programMode);
            var snapDrv = c.Entry.Driver ?? DriverProfileCatalog.DefaultPredictable;
            var snapTyreCond = DriverTraitEvaluator.ComputeTyreCondition(snapDrv, _programMode, _isRaceMode, c.CompletedLaps);

            snapshots.Add(new CarFrameSnapshot(
                CarId: c.Entry.CarId,
                Code: c.Entry.Code,
                DisplayName: c.Entry.DisplayName,
                VehicleProfileId: c.Entry.VehicleProfileId,
                PrimaryHex: c.Entry.PrimaryHex,
                SecondaryHex: c.Entry.SecondaryHex,
                X: c.Body.X,
                Y: c.Body.Y,
                HeadingRadians: c.Body.HeadingRad,
                SteerRadians: c.Body.SteerRad,
                SpeedMps: c.Body.Vx,
                Throttle: c.Body.Throttle,
                Brake: c.Body.Brake,
                Gear: c.Body.Gear,
                EngineRpm: c.Body.EngineRpm,
                LatG: c.Body.MeasuredAyMps2 / g0,
                LongG: c.Body.MeasuredAxMps2 / g0,
                TyreUtilization: c.Body.TyreUtilization,
                TrackSMeters: c.LastSMeters,
                LateralOffsetMeters: proj.LateralOffsetMeters,
                BodyWidthMeters: c.Profile.BodyWidthMeters,
                BodyLengthMeters: c.Profile.BodyLengthMeters,
                Surface: c.Body.DominantSurface,
                TacticalState: c.TacticalState,
                Position: pos + 1,
                CompletedLaps: c.CompletedLaps,
                TotalDistanceMeters: c.TotalDistanceMeters,
                GapToLeaderSeconds: gapSec,
                CurrentLapTimeSeconds: Math.Max(0.0, simTime - c.CurrentLapStartTimeSec),
                LastLapTimeSeconds: c.LastLapTimeSec,
                BestLapTimeSeconds: c.BestLapTimeSec,
                CurrentSectorTimes: c.SectorTimes.ToArray(),
                BestSectorTimes: c.BestSectorTimes.ToArray(),
                IsSlipping: Math.Abs(c.Body.RearSlipRad) > 0.12 || Math.Abs(c.Body.FrontSlipRad) > 0.14,
                Finished: c.Finished,
                ActiveStrategy: c.Entry.Strategy,
                DriverPhase: driverPhase,
                DriverDecision: driverDecision,
                TyreCondition: snapTyreCond,
                DriverName: snapDrv.Name,
                DriverArchetype: snapDrv.ArchetypeLabel));
        }

        // Interpolate Best-Lap Ghost pose in Hotlap Lab
        GhostPoseSnapshot? ghost = null;
        if (!_isRaceMode && _bestLap is not null && _bestLap.Samples.Count >= 2 && _cars.Count > 0)
        {
            var player = _cars[0];
            var curLapElapsed = Math.Max(0.0, simTime - player.CurrentLapStartTimeSec);
            ghost = SampleGhostAtTime(_bestLap, curLapElapsed, player.LastSMeters, player.Profile);
        }

        var activeTelemetry = !_isRaceMode && _cars.Count > 0
            ? (IReadOnlyList<TelemetryPoint>)_cars[0].CurrentLapSamples.ToArray()
            : [];

        // Live braking zones preview while on Lap 1 before first lap completes
        var activeBraking = _latestBrakingZones.Count > 0
            ? _latestBrakingZones
            : (!_isRaceMode && _track is not null && activeTelemetry.Count >= 10
                ? BrakingZoneAnalyzer.Analyze(_track, activeTelemetry)
                : []);

        return new SimulationSessionSnapshot(
            IsRaceMode: _isRaceMode,
            ProgramMode: _programMode,
            IsRunning: !_clock.IsPaused,
            SimTimeSeconds: simTime,
            PlaybackRate: _clock.PlaybackRate,
            TargetLaps: _targetLaps,
            FollowedCarId: _followedCarId,
            Cars: snapshots,
            Ghost: ghost,
            ActiveLapTelemetry: activeTelemetry,
            BestLap: _bestLap,
            CompletedLaps: _completedLaps.ToArray(),
            LatestBrakingZones: activeBraking,
            OverallBestSectorTimes: _overallBestSectors.ToArray(),
            Events: _events.TakeLast(12).Reverse().ToArray(),
            LearningFeedback: BuildLearningFeedback());
    }

    public IReadOnlyList<LearnedTrajectoryProfile> ConsumeUpdatedLearnedProfiles()
    {
        if (_dirtyLearnedKeys.Count == 0)
            return [];

        var results = new List<LearnedTrajectoryProfile>(_dirtyLearnedKeys.Count);
        foreach (var key in _dirtyLearnedKeys)
        {
            if (_learnedProfiles.TryGetValue(key, out var prof))
                results.Add(prof);
        }
        _dirtyLearnedKeys.Clear();
        return results;
    }

    private void LoadLearnedProfiles(IReadOnlyList<LearnedTrajectoryProfile>? profiles)
    {
        _learnedProfiles.Clear();
        _dirtyLearnedKeys.Clear();
        if (profiles is null) return;
        foreach (var p in profiles)
        {
            var key = LearnedTrajectoryProfile.BuildKey(p.GeometryHash, p.VehicleProfileId, p.Circumstance);
            _learnedProfiles[key] = p;
        }
        _lastLearningStatus = _learnedProfiles.Count > 0
            ? $"Loaded {_learnedProfiles.Count} learned line profile(s) from SQLite."
            : "Ready — clean 120 Hz laps will refine the racing line.";
    }

    private PlannedTrajectory SelectTrajectoryForContext(
        CompiledTrack track,
        string vehicleProfileId,
        PlannedTrajectory fallbackTrajectory,
        TrackSurfaceCondition condition,
        bool hadTraffic,
        double tyreCondition)
    {
        // Only override with learned line when Auto-Learn is enabled or EmpiricalLearned is explicitly chosen
        if (!_autoLearn && fallbackTrajectory.Objective != RacingLineObjective.EmpiricalLearned)
            return fallbackTrajectory;

        var circ = TrajectoryLearningEngine.ClassifyCircumstance(condition, hadTraffic, tyreCondition);
        var key = LearnedTrajectoryProfile.BuildKey(track.GeometryHash, vehicleProfileId, circ);
        if (_learnedProfiles.TryGetValue(key, out var profile) && profile.CleanLapsAnalyzed > 0)
            return profile.LearnedTrajectory;

        // Graceful fallback: if WornTyres hasn't been learned yet, reuse DryQualifying learned line if available
        if (circ == TrajectoryCircumstance.DryWornTyres)
        {
            var qualiKey = LearnedTrajectoryProfile.BuildKey(track.GeometryHash, vehicleProfileId, TrajectoryCircumstance.DryQualifying);
            if (_learnedProfiles.TryGetValue(qualiKey, out var qualiProf) && qualiProf.CleanLapsAnalyzed > 0)
                return qualiProf.LearnedTrajectory;
        }

        return fallbackTrajectory;
    }

    private IReadOnlyList<LearnedPassingArc>? GetPassingArcsForVehicle(string geometryHash, string vehicleProfileId)
    {
        var key = LearnedTrajectoryProfile.BuildKey(geometryHash, vehicleProfileId, TrajectoryCircumstance.RaceTrafficAlternate);
        return _learnedProfiles.TryGetValue(key, out var prof) ? prof.PassingArcs : null;
    }

    private void ProcessLapForLearning(CompiledTrack track, CarAgent car, RecordedLap lap)
    {
        var circ = TrajectoryLearningEngine.ClassifyCircumstance(lap.SurfaceCondition, lap.HadTraffic, lap.AverageTyreCondition);
        var key = LearnedTrajectoryProfile.BuildKey(track.GeometryHash, car.Profile.Id, circ);
        _learnedProfiles.TryGetValue(key, out var existing);

        var outcome = TrajectoryLearningEngine.LearnFromLap(track, car.Profile, car.BaselineTrajectory, lap, existing);
        _learnedProfiles[key] = outcome.Profile;
        _dirtyLearnedKeys.Add(key);
        _lastLearningStatus = outcome.StatusMessage;

        if (outcome.Accepted && (outcome.CornersImproved > 0 || outcome.NewBestRealizedLap))
        {
            // Closed-loop Level 2 feedback: immediately adopt the refined trajectory for upcoming laps!
            if (circ != TrajectoryCircumstance.RaceTrafficAlternate)
                car.Trajectory = outcome.Profile.LearnedTrajectory;

            if (outcome.CornersImproved > 0)
                AddEvent(car.Entry.Code, outcome.StatusMessage, "success");
        }
        else if (!outcome.Accepted)
        {
            AddEvent(car.Entry.Code, outcome.StatusMessage, "warn");
        }
    }

    private void RecordCleanRacePass(CompiledTrack track, CarAgent car)
    {
        if (!car.ActivePassSide.HasValue) return;
        var key = LearnedTrajectoryProfile.BuildKey(track.GeometryHash, car.Profile.Id, TrajectoryCircumstance.RaceTrafficAlternate);
        if (!_learnedProfiles.TryGetValue(key, out var existing))
        {
            existing = TrajectoryLearningEngine.CreateSeedProfile(track, car.Profile, car.BaselineTrajectory, TrajectoryCircumstance.RaceTrafficAlternate);
        }

        var updated = TrajectoryLearningEngine.RecordCleanPassingArc(
            track,
            existing,
            car.ActivePassS,
            car.ActivePassSide.Value,
            car.ActivePassLateralOffset,
            car.ActivePassSpeedMps);

        _learnedProfiles[key] = updated;
        _dirtyLearnedKeys.Add(key);
        _lastLearningStatus = $"Validated clean {car.ActivePassSide.Value} passing arc ({updated.PassingArcs.Count} race arcs stored).";
    }

    private TrajectoryLearningFeedback? BuildLearningFeedback()
    {
        if (_track is null || _cars.Count == 0)
            return null;

        var focusCar = _cars.FirstOrDefault(c => c.Entry.CarId == _followedCarId) ?? _cars[0];
        var drv = focusCar.Entry.Driver ?? DriverProfileCatalog.DefaultPredictable;
        var tyreCond = DriverTraitEvaluator.ComputeTyreCondition(drv, _programMode, _isRaceMode, focusCar.CompletedLaps);
        var activeCirc = TrajectoryLearningEngine.ClassifyCircumstance(_surfaceCondition, hadTraffic: false, tyreCond);

        var key = LearnedTrajectoryProfile.BuildKey(_track.GeometryHash, focusCar.Profile.Id, activeCirc);
        _learnedProfiles.TryGetValue(key, out var activeProf);

        var passKey = LearnedTrajectoryProfile.BuildKey(_track.GeometryHash, focusCar.Profile.Id, TrajectoryCircumstance.RaceTrafficAlternate);
        var passCount = _learnedProfiles.TryGetValue(passKey, out var passProf) ? passProf.PassingArcs.Count : 0;

        var topInsights = activeProf is not null
            ? activeProf.CornerInsights
                .OrderBy(i => i.TimeDeltaSeconds)
                .Take(4)
                .ToArray()
            : [];

        return new TrajectoryLearningFeedback(
            AutoLearnEnabled: _autoLearn,
            SurfaceCondition: _surfaceCondition,
            ActiveCircumstance: activeCirc,
            CleanLapsAnalyzed: activeProf?.CleanLapsAnalyzed ?? 0,
            AcceptedCornerUpdates: activeProf?.AcceptedCornerUpdates ?? 0,
            RejectedLapsCount: activeProf?.RejectedLapsCount ?? 0,
            BestRealizedLapSeconds: activeProf is { BestRealizedLapSeconds: > 0 } ? activeProf.BestRealizedLapSeconds : null,
            CompositeBestLapSeconds: activeProf is { CompositeBestLapSeconds: > 0 } ? activeProf.CompositeBestLapSeconds : null,
            LastStatusMessage: _lastLearningStatus,
            TopCornerInsights: topInsights,
            ValidatedPassingArcCount: passCount);
    }

    private void RecordSectorBest(CarAgent car, int sectorIndex, double timeSec)
    {
        if (timeSec <= 0.25) return;
        if (!car.BestSectorTimes[sectorIndex].HasValue || timeSec < car.BestSectorTimes[sectorIndex]!.Value)
            car.BestSectorTimes[sectorIndex] = timeSec;
        if (!_overallBestSectors[sectorIndex].HasValue || timeSec < _overallBestSectors[sectorIndex]!.Value)
            _overallBestSectors[sectorIndex] = timeSec;
    }

    private static CarAgent CreateAgentOnTrack(
        CompiledTrack track,
        RaceCarEntry entry,
        VehicleProfile profile,
        PlannedTrajectory baselineTrajectory,
        PlannedTrajectory activeTrajectory,
        double startS,
        double? lateralOffsetOverride,
        bool rollingStart)
    {
        var totalL = Math.Max(1.0, track.LengthMeters);
        var trackSample = TrackSurfaceSampler.Project(
            track,
            track.Samples[Math.Clamp((int)(startS / totalL * track.Samples.Count) % track.Samples.Count, 0, track.Samples.Count - 1)].PositionMeters);
        var plan = PathFollowingDriver.SampleTrajectoryAt(activeTrajectory, startS, totalL);

        var offset = lateralOffsetOverride ?? plan.LateralOffsetMeters;
        var pos = trackSample.Sample.PositionMeters + trackSample.Sample.LeftNormal * offset;
        var startVx = rollingStart ? Math.Max(18.0, plan.TargetSpeedMps * 0.78) : 0.0;

        var body = new VehiclePhysicsBody
        {
            X = pos.X,
            Y = pos.Y,
            HeadingRad = trackSample.Sample.HeadingRadians,
            Vx = startVx,
            EngineRpm = profile.IdleRpm,
            LastTrackSampleIndex = trackSample.SampleIndex
        };

        return new CarAgent
        {
            Entry = entry,
            Profile = profile,
            BaselineTrajectory = baselineTrajectory,
            Trajectory = activeTrajectory,
            Body = body,
            LastSMeters = startS
        };
    }

    private static GhostPoseSnapshot SampleGhostAtTime(RecordedLap bestLap, double lapElapsedSec, double playerS, VehicleProfile profile)
    {
        var samples = bestLap.Samples;
        var targetT = lapElapsedSec % Math.Max(0.5, bestLap.LapTimeSeconds);

        // Pose of ghost at current elapsed lap time
        var idx = 0;
        while (idx < samples.Count - 2 && samples[idx + 1].LapTimeSec < targetT)
            idx++;

        var a = samples[idx];
        var b = samples[Math.Min(samples.Count - 1, idx + 1)];
        var span = Math.Max(1e-5, b.LapTimeSec - a.LapTimeSec);
        var t = Math.Clamp((targetT - a.LapTimeSec) / span, 0.0, 1.0);

        // Delta vs ghost at player's current track station S
        var ghostAtPlayerS = samples.OrderBy(p => Math.Abs(p.SMeters - playerS)).First();
        var deltaSec = lapElapsedSec - ghostAtPlayerS.LapTimeSec;

        return new GhostPoseSnapshot(
            X: a.X + (b.X - a.X) * t,
            Y: a.Y + (b.Y - a.Y) * t,
            HeadingRadians: a.HeadingRadians + WrapAngle(b.HeadingRadians - a.HeadingRadians) * t,
            DeltaSeconds: deltaSec,
            BodyWidthMeters: profile.BodyWidthMeters,
            BodyLengthMeters: profile.BodyLengthMeters);
    }

    private static (string Phase, string Decision) DescribeDriverDecision(
        CarAgent c,
        CompiledTrack? track,
        bool isRaceMode,
        HotlapProgramMode programMode)
    {
        var g0 = UnitConversions.StandardGravityMps2;
        var absLatG = Math.Abs(c.Body.MeasuredAyMps2) / g0;
        var brkG = c.Body.MeasuredAxMps2 < 0 ? -c.Body.MeasuredAxMps2 / g0 : 0.0;

        var gripPct = c.Entry.Strategy switch
        {
            DriverStrategy.Safe => "86%",
            DriverStrategy.Balanced => "94%",
            DriverStrategy.Push => "98.5%",
            _ => "100%"
        };

        var cornerHint = "straight";
        if (track is { CornerLabels.Count: > 0 })
        {
            var totalL = Math.Max(1.0, track.LengthMeters);
            CompiledCornerLabel? nextCorner = null;
            var bestAhead = double.MaxValue;
            foreach (var cl in track.CornerLabels)
            {
                var d = cl.ActiveSMeters - c.LastSMeters;
                if (d < -18.0) d += totalL;
                if (d >= -18.0 && d < bestAhead)
                {
                    bestAhead = d;
                    nextCorner = cl;
                }
            }
            if (nextCorner is not null)
                cornerHint = bestAhead <= 20.0 ? $"T{nextCorner.ActiveNumber} apex" : $"T{nextCorner.ActiveNumber} in {bestAhead:0}m";
        }

        if (c.Finished)
            return ("COOL-DOWN", "Stint complete · cruising back to pits");

        if (c.Body.DominantSurface is SurfaceMaterial.Gravel or SurfaceMaterial.Grass)
            return ("RECOVER", $"Off-track ({c.Body.DominantSurface}) · easing throttle to rejoin");

        if (Math.Abs(c.Body.RearSlipRad) > 0.12 && c.Body.Throttle > 0.2)
            return ("TRACTION CTRL", $"Modulating rear slip ({c.Body.RearSlipRad * 57.3:0.0}°) out of {cornerHint}");

        if (c.Body.Brake > 0.25 && absLatG > 0.75)
            return ("TRAIL BRAKE", $"Blending brake ({brkG:0.1}g) + turn-in ({absLatG:0.1}g) for {cornerHint}");

        if (c.Body.Brake > 0.25)
            return ("HARD BRAKE", $"Threshold braking ({brkG:0.1}g) for {cornerHint} · {gripPct} grip");

        if (absLatG > 1.15)
            return ("APEX CLIP", $"Holding optimal line through {cornerHint} ({absLatG:0.1}g)");

        if (c.Body.Throttle > 0.85)
        {
            var modeTag = isRaceMode ? c.TacticalState.ToString() : programMode switch
            {
                HotlapProgramMode.Reconnaissance => "Recon sighting",
                HotlapProgramMode.LongRun => "Long-run rhythm",
                _ => "Quali attack"
            };
            return ("FULL THROTTLE", $"{modeTag} ({gripPct} grip) · {cornerHint}");
        }

        return ("COAST / BALANCE", $"Balancing chassis weight into {cornerHint}");
    }

    private void AddEvent(string code, string message, string severity)
    {
        _events.Add(new RaceIncidentEvent(_clock.SimulationTimeSeconds, code, message, severity));
        if (_events.Count > 60)
            _events.RemoveAt(0);
    }

    private static double WrapAngle(double angle)
    {
        while (angle > Math.PI) angle -= 2.0 * Math.PI;
        while (angle < -Math.PI) angle += 2.0 * Math.PI;
        return angle;
    }

    private static string FormatTime(double sec)
    {
        var m = (int)(sec / 60.0);
        var s = sec - m * 60.0;
        return m > 0 ? $"{m}:{s:00.000}" : $"{s:0.000}s";
    }
}
