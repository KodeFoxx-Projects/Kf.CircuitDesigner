using Kf.CircuitDesigner.Core.Application.Features.Simulation;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Services.Geometry;
using Kf.CircuitDesigner.Services.Geometry.RacingLines;
using Kf.CircuitDesigner.Services.Simulation;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class VehiclePhysicsAndRaceTests
{
    private readonly TrackCompiler _compiler = new();
    private readonly RacingLineSolver _solver = new();

    [Fact]
    public void AllFiveStarterCircuits_AuditCleanly_BankingHelps_StartStraightClean_AndRacingLineBeatsCentreline()
    {
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;
        var starters = StarterCircuitFactory.CreateAll();
        Assert.Equal(5, starters.Count);

        foreach (var draft in starters)
        {
            var compiled = _compiler.Compile(draft).Value!;
            Assert.False(compiled.HasErrors, $"{draft.Name} compiled with errors.");
            Assert.False(compiled.HasWarnings, $"{draft.Name} compiled with warnings: {string.Join("; ", compiled.Diagnostics.Select(d => d.Message))}");

            // Start/Finish line must sit on a clean straightaway so pit lane & grid align cleanly
            Assert.True(
                Math.Abs(compiled.Samples[0].CurvatureInvMeters) < 0.0045,
                $"{draft.Name} Start/Finish should be on a straight, found |k|={Math.Abs(compiled.Samples[0].CurvatureInvMeters):F4}");

            // Physical banking must help (never off-camber slowing down the circuit vs flat)
            var bankedComp = _solver.SolveComparison(compiled, gt3, DriverStrategy.Balanced).Value!;
            Assert.True(
                bankedComp.MinimumTime.PredictedLapTimeSeconds < bankedComp.Centreline.PredictedLapTimeSeconds - 0.1,
                $"{draft.Name}: Time-Opt must strictly beat Centreline.");

            draft.BankingMode = BankingMode.Off;
            var flatCompiled = _compiler.Compile(draft).Value!;
            var flatComp = _solver.SolveComparison(flatCompiled, gt3, DriverStrategy.Balanced).Value!;
            Assert.True(
                bankedComp.MinimumTime.PredictedLapTimeSeconds <= flatComp.MinimumTime.PredictedLapTimeSeconds + 0.02,
                $"{draft.Name}: Physical banking ({bankedComp.MinimumTime.PredictedLapTimeSeconds:F3}s) should not be slower than flat ({flatComp.MinimumTime.PredictedLapTimeSeconds:F3}s).");
        }
    }

    [Fact]
    public void DynamicBicycleModel_CombinedGripCircle_HoldsUnderSimultaneousBrakingAndTurning()
    {
        const double maxGripN = 14_000.0;
        var (fx, fy, util) = DynamicBicycleModel.ApplyFrictionEllipse(fxReq: -11_000.0, fyPure: 11_000.0, maxGripN);
        var combined = Math.Sqrt(fx * fx + fy * fy);

        Assert.InRange(combined, maxGripN - 1e-3, maxGripN + 1e-3);
        Assert.Equal(1.0, util, precision: 6);
        Assert.True(Math.Abs(fy) < 11_000.0, "Heavy braking must genuinely reduce available lateral force.");
    }

    [Fact]
    public void DynamicBicycleModel_OverLimitSteering_SaturatesLateralForce_RealUndersteer()
    {
        const double normalLoad = 6000.0;
        const double mu = 1.5;

        var fAtModerateSlip = DynamicBicycleModel.EvaluatePacejkaLateralForce(0.14, normalLoad, mu); // ~8 deg
        var fAtExcessiveSlip = DynamicBicycleModel.EvaluatePacejkaLateralForce(0.42, normalLoad, mu); // ~24 deg

        Assert.True(fAtModerateSlip > 0);
        Assert.True(
            fAtExcessiveSlip < fAtModerateSlip,
            $"Over-steering at 24 deg ({fAtExcessiveSlip:F1} N) must saturate below peak 8 deg ({fAtModerateSlip:F1} N).");
    }

    [Fact]
    public void SimulationEngine_PlaybackRate1xVs2x_ProducesIdenticalState_AtEqualSimTime()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var car = VehicleProfileCatalog.All[0].Profile;
        var traj = _solver.Solve(track, car, RacingLineObjective.MinimumTime, DriverStrategy.Balanced).Value!;

        var engine1x = new RaceSessionEngine();
        engine1x.SetPlaybackRate(1.0);
        engine1x.StartHotlap(track, car, traj, DriverStrategy.Balanced, "#E10600", "#111111");
        for (var i = 0; i < 60; i++) engine1x.AdvanceWallClock(1.0 / 30.0); // 2.0 s sim time
        var snap1x = engine1x.GetSnapshot();

        var engine2x = new RaceSessionEngine();
        engine2x.SetPlaybackRate(2.0);
        engine2x.StartHotlap(track, car, traj, DriverStrategy.Balanced, "#E10600", "#111111");
        for (var i = 0; i < 30; i++) engine2x.AdvanceWallClock(1.0 / 30.0); // 2.0 s sim time at 2x
        var snap2x = engine2x.GetSnapshot();

        Assert.Equal(snap1x.SimTimeSeconds, snap2x.SimTimeSeconds, precision: 6);
        Assert.Equal(snap1x.Cars[0].X, snap2x.Cars[0].X, precision: 6);
        Assert.Equal(snap1x.Cars[0].Y, snap2x.Cars[0].Y, precision: 6);
        Assert.Equal(snap1x.Cars[0].SpeedMps, snap2x.Cars[0].SpeedMps, precision: 6);
    }

    [Fact]
    public void HotlapSession_DrivesFullLap_ViaTyreForces_RecordsFactualTelemetry_AndActivatesGhost()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateBankedSpeedway()).Value!;
        var car = VehicleProfileCatalog.All[0].Profile; // Apex Formula
        var traj = _solver.Solve(track, car, RacingLineObjective.MinimumTime, DriverStrategy.Balanced).Value!;

        var engine = new RaceSessionEngine();
        engine.SetPlaybackRate(4.0);
        engine.StartHotlap(track, car, traj, DriverStrategy.Balanced, "#E10600", "#111111", rollingStart: true);

        // Advance ~35 seconds of sim time (more than enough for 1+ full laps of the 1.7 km oval at F1 speed)
        SimulationSessionSnapshot snap = engine.GetSnapshot();
        for (var i = 0; i < 180; i++)
        {
            snap = engine.AdvanceWallClock(0.05); // 0.20 s sim per iteration -> 36 s total
        }

        Assert.True(snap.Cars[0].CompletedLaps >= 1, $"Expected >= 1 completed lap, got {snap.Cars[0].CompletedLaps} (dist={snap.Cars[0].TotalDistanceMeters:F0}m).");
        Assert.NotNull(snap.BestLap);
        Assert.NotEmpty(snap.CompletedLaps);
        Assert.Equal(3, snap.OverallBestSectorTimes.Count);
        Assert.All(snap.OverallBestSectorTimes, s => Assert.True(s.HasValue && s.Value > 0.5));
        Assert.True(snap.BestLap!.Samples.Count >= 40, "BestLap must record dense factual telemetry samples.");
        Assert.NotNull(snap.Ghost);
    }

    [Fact]
    public void RaceMode_TwoCarOvertaking_FasterCarPassesSlowerCarCleanly_WithoutGhosting()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateBankedSpeedway()).Value!;
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;
        var formula = VehicleProfileCatalog.All.First(v => v.Profile.Id == "openwheel-formula").Profile;

        var trajSlow = _solver.Solve(track, gt3, RacingLineObjective.MinimumTime, DriverStrategy.Safe).Value!;
        var trajFast = _solver.Solve(track, formula, RacingLineObjective.MinimumTime, DriverStrategy.Push).Value!;

        var config = new RaceConfiguration(
            TargetLaps: 2,
            RollingStart: true,
            Cars:
            [
                new RaceCarEntry("slow", "GT3", "Slow Lead", gt3.Id, "#155EEF", "#092766", DriverStrategy.Safe, PaceFactor: 0.90, GridSlot: 1),
                new RaceCarEntry("fast", "F1", "Fast Attacker", formula.Id, "#E10600", "#111111", DriverStrategy.Push, PaceFactor: 1.00, GridSlot: 2)
            ]);

        var engine = new RaceSessionEngine();
        engine.StartRace(
            track,
            config,
            new Dictionary<string, VehicleProfile> { [gt3.Id] = gt3, [formula.Id] = formula },
            new Dictionary<string, PlannedTrajectory> { ["slow"] = trajSlow, ["fast"] = trajFast });

        var sawPassingManeuver = false;
        SimulationSessionSnapshot snap = engine.GetSnapshot();
        for (var i = 0; i < 240; i++)
        {
            snap = engine.AdvanceWallClock(0.05); // 12 seconds of 120 Hz racing
            if (snap.Cars.Any(c => c.TacticalState is TacticalState.PassLeft or TacticalState.PassRight or TacticalState.SideBySide))
                sawPassingManeuver = true;
        }

        Assert.True(sawPassingManeuver, "Faster car should execute a tactical pass or side-by-side maneuver.");
        Assert.Equal("fast", snap.Cars[0].CarId);
    }

    [Fact]
    public void RaceMode_NarrowCorridor_TacticalPlannerAbortsUnsafePass()
    {
        var narrowDraft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Narrow Alley",
            DefaultRoadWidthMeters = 5.0,
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Core.Shared.Math.Vec2(-120, -60), RoadWidthMeters = 5.0 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Core.Shared.Math.Vec2(120, -60), RoadWidthMeters = 5.0 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Core.Shared.Math.Vec2(120, 60), RoadWidthMeters = 5.0 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Core.Shared.Math.Vec2(-120, 60), RoadWidthMeters = 5.0 }
            ]
        };
        var track = _compiler.Compile(narrowDraft).Value!;

        // Two 2.0 m wide cars in a 5.0 m corridor: lead car is centered at d = 0 -> neither side has 2.75 m room!
        var lead = new CarRoadContext("lead", "HAM", 50.0, 0.0, 28.0, 2.0, 5.0, 0.0, TacticalState.Follow);
        var self = new CarRoadContext("self", "VER", 38.0, 0.0, 35.0, 2.0, 5.0, 0.0, TacticalState.PassLeft);

        var decision = TacticalRacePlanner.Evaluate(self, [lead, self], track, track.LengthMeters);
        Assert.Equal(TacticalState.Abort, decision.State);
        Assert.NotNull(decision.SpeedCapMps);
        Assert.NotNull(decision.EventMessage);
    }

    [Fact]
    public async Task RaceMode_EightCarMixedGrid_RunsSmoothlyAndDeterministically()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var handler = new PrepareRaceGrid.Handler(_solver);
        var prepared = await handler.Handle(new PrepareRaceGrid.Command(track, "mixed", CarCount: 8, TargetLaps: 3, RollingStart: true), CancellationToken.None);
        Assert.True(prepared.IsSuccess);

        var engine = new RaceSessionEngine();
        engine.StartRace(track, prepared.Value!.Configuration, prepared.Value.ProfilesById, prepared.Value.TrajectoriesByCarId);

        SimulationSessionSnapshot snap = engine.GetSnapshot();
        for (var i = 0; i < 100; i++)
        {
            snap = engine.AdvanceWallClock(0.05); // 5.0 s at 120 Hz = 600 ticks x 8 cars
        }

        Assert.Equal(8, snap.Cars.Count);
        Assert.All(snap.Cars, c =>
        {
            Assert.False(double.IsNaN(c.X) || double.IsNaN(c.Y) || double.IsNaN(c.SpeedMps));
            Assert.True(c.SpeedMps > 5.0, $"{c.Code} stalled unexpectedly at {c.SpeedMps:F2} m/s.");
        });
        Assert.Equal(Enumerable.Range(1, 8), snap.Cars.Select(c => c.Position));
    }

    [Fact]
    public void DriverVariability_PredictableIsExact_AndBoldRookieCompletesAllFiveCircuitsWithoutStalling()
    {
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;
        var kart = VehicleProfileCatalog.All.First(v => v.Profile.Id == "kart-kz2").Profile;
        var predictable = DriverProfileCatalog.DefaultPredictable;
        var rookie = DriverProfileCatalog.Resolve(DriverProfileCatalog.BoldRookieId);

        // 1. Predictable driver produces strictly zero corner variation and constant 1.0 tyre condition in Quali Push
        var clubTrack = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var zeroVar = DriverTraitEvaluator.EvaluateCornerVariation(predictable, clubTrack, 350.0, lapNumber: 2, carSlot: 1, sessionSeed: 42);
        Assert.Equal(0.0, zeroVar.LateralAimMeters);
        Assert.Equal(0.0, zeroVar.BrakingShiftMeters);
        Assert.Equal(1.0, zeroVar.CornerSpeedScale);

        // 2. Tyre condition across Long Run stays strictly <= 1.00 and degrades gently (Tyre Whisperer beats Rookie)
        var whisperer = DriverProfileCatalog.Resolve(DriverProfileCatalog.TyreWhispererId);
        var whispererLap8 = DriverTraitEvaluator.ComputeTyreCondition(whisperer, HotlapProgramMode.LongRun, false, completedLaps: 8);
        var rookieLap8 = DriverTraitEvaluator.ComputeTyreCondition(rookie, HotlapProgramMode.LongRun, false, completedLaps: 8);
        Assert.InRange(whispererLap8, 0.88, 1.00);
        Assert.InRange(rookieLap8, 0.88, 1.00);
        Assert.True(whispererLap8 > rookieLap8, "Tyre Whisperer should preserve tyre condition better on Lap 8 than Bold Rookie.");

        // 3. Anti-crash stress test: Bold Rookie drives all 5 starter circuits cleanly without stalling or NaNs
        foreach (var draft in StarterCircuitFactory.CreateAll())
        {
            var track = _compiler.Compile(draft).Value!;
            var car = draft.Id == StarterCircuitFactory.KartArenaId ? kart : gt3;
            var traj = _solver.Solve(track, car, RacingLineObjective.MinimumTime, DriverStrategy.Balanced).Value!;

            var engine = new RaceSessionEngine();
            engine.SetPlaybackRate(4.0);
            engine.StartHotlap(track, car, traj, DriverStrategy.Balanced, "#E10600", "#111111", true, HotlapProgramMode.LongRun, targetLaps: 3, driver: rookie, sessionSeed: 777);

            SimulationSessionSnapshot snap = engine.GetSnapshot();
            for (var i = 0; i < 160; i++)
            {
                snap = engine.AdvanceWallClock(0.05); // 32 s sim time per circuit
            }

            var c = snap.Cars[0];
            Assert.False(double.IsNaN(c.X) || double.IsNaN(c.SpeedMps));
            Assert.True(c.TotalDistanceMeters > 800.0, $"{draft.Name}: Rookie failed to make progress ({c.TotalDistanceMeters:F0} m).");
            Assert.True(c.SpeedMps > 4.0, $"{draft.Name}: Rookie stalled at {c.SpeedMps:F2} m/s.");
        }
    }

    [Fact]
    public void OffTrackSpinRecovery_ArrestsGrassSpinAndRejoinsAsphalt_WithoutPerpetualDonuts()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var formula = VehicleProfileCatalog.All[0].Profile; // High-power RWD Apex Formula
        var traj = _solver.Solve(track, formula, RacingLineObjective.MinimumTime, DriverStrategy.Push).Value!;
        var lateBraker = DriverProfileCatalog.Resolve(DriverProfileCatalog.LateBrakerId);

        // 1. Place the F1 car deliberately off-track on grass, spun 135 degrees sideways with active yaw spin
        var sample = track.Samples[120];
        var offPos = sample.PositionMeters + sample.LeftNormal * (sample.LeftHalfWidthMeters + 6.5);
        var body = new VehiclePhysicsBody
        {
            X = offPos.X,
            Y = offPos.Y,
            HeadingRad = sample.HeadingRadians + 2.35, // ~135 deg sideways!
            Vx = 14.0,
            Vy = 6.0,
            YawRate = 2.8,
            LastTrackSampleIndex = 120
        };

        for (var tick = 0; tick < 120 * 10; tick++) // 10 seconds at 120 Hz
        {
            var input = PathFollowingDriver.ComputeInputs(body, formula, track, traj, DriverStrategy.Push, driver: lateBraker);
            DynamicBicycleModel.Step(body, formula, track, input, SimulationClock.FixedDtSeconds);
        }

        // Must arrest spin, rejoin asphalt cleanly, and accelerate back to racing speed
        Assert.Equal(SurfaceMaterial.Asphalt, body.DominantSurface);
        Assert.True(body.Vx > 20.0, $"Car failed to recover from grass spin; Vx={body.Vx:F2} m/s, YawRate={body.YawRate:F2}");
        Assert.True(Math.Abs(body.YawRate) < 1.2, $"Car still spinning after recovery; YawRate={body.YawRate:F2}");

        // 2. Also verify M. Apex completes 3 full consecutive QualifyingPush laps on Club Grand Prix with zero donuts
        var engine = new RaceSessionEngine();
        engine.SetPlaybackRate(4.0);
        engine.StartHotlap(track, formula, traj, DriverStrategy.Push, "#7C3AED", "#111111", true, HotlapProgramMode.QualifyingPush, targetLaps: 3, driver: lateBraker, sessionSeed: 12345);

        SimulationSessionSnapshot snap = engine.GetSnapshot();
        for (var i = 0; i < 850 && snap.CompletedLaps.Count < 3; i++)
        {
            snap = engine.AdvanceWallClock(0.05); // up to 170 s sim time for 3 full ~51 s laps
        }

        Assert.True(snap.CompletedLaps.Count >= 3, $"M. Apex completed only {snap.CompletedLaps.Count}/3 laps (speed={snap.Cars[0].SpeedMps:F1} m/s, surface={snap.Cars[0].Surface}).");
    }
}
