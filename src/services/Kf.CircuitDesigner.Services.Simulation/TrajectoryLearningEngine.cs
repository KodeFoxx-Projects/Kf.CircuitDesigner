using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Core.Shared.Units;

namespace Kf.CircuitDesigner.Services.Simulation;

public sealed record LapLearningOutcome(
    bool Accepted,
    bool NewBestRealizedLap,
    int CornersImproved,
    TrajectoryCircumstance Circumstance,
    string StatusMessage,
    LearnedTrajectoryProfile Profile);

/// <summary>
/// Closed-loop empirical trajectory learning engine (Levels 1, 2, and 3):
/// - Level 1: Captures clean 120 Hz best realized laps and explains HOW each corner was raced faster.
/// - Level 2: Corner-by-corner (entry -> apex -> full exit straight) smooth C² lateral &amp; speed refinement
///            strictly inside legal vehicle corridors — never inflates tyre grip or accepts off-track shortcuts.
/// - Level 3: Separates learned knowledge by physical circumstance (Dry Quali, Worn Tyres, Wet Track, Race Traffic)
///            and records empirically validated clean passing arcs for Race Mode tactical planning.
/// </summary>
public static class TrajectoryLearningEngine
{
    private readonly record struct CornerWindow(
        int CornerNumber,
        string CornerName,
        double StartS,
        double ApexS,
        double EndS,
        bool WrapsAround);

    public static TrajectoryCircumstance ClassifyCircumstance(
        TrackSurfaceCondition surfaceCondition,
        bool hadTraffic,
        double averageTyreCondition)
    {
        if (surfaceCondition is TrackSurfaceCondition.Damp or TrackSurfaceCondition.Wet)
            return TrajectoryCircumstance.WetTrack;

        if (hadTraffic)
            return TrajectoryCircumstance.RaceTrafficAlternate;

        if (averageTyreCondition < 0.96)
            return TrajectoryCircumstance.DryWornTyres;

        return TrajectoryCircumstance.DryQualifying;
    }

    public static LearnedTrajectoryProfile CreateSeedProfile(
        CompiledTrack track,
        VehicleProfile vehicle,
        PlannedTrajectory baselineTrajectory,
        TrajectoryCircumstance circumstance)
    {
        var key = LearnedTrajectoryProfile.BuildKey(track.GeometryHash, vehicle.Id, circumstance);
        var clonedTraj = CloneAsEmpirical(baselineTrajectory, "Initial theoretical baseline — awaiting clean 120 Hz laps.");
        return new LearnedTrajectoryProfile(
            Id: key,
            GeometryHash: track.GeometryHash,
            VehicleProfileId: vehicle.Id,
            Circumstance: circumstance,
            BaselineLapSeconds: baselineTrajectory.PredictedLapTimeSeconds,
            BestRealizedLapSeconds: 0.0,
            CompositeBestLapSeconds: 0.0,
            CleanLapsAnalyzed: 0,
            AcceptedCornerUpdates: 0,
            RejectedLapsCount: 0,
            LastLearnedDriver: "Theoretical QP",
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            LearnedTrajectory: clonedTraj,
            BestRealizedLapSamples: [],
            CornerInsights: [],
            PassingArcs: []);
    }

    public static LapLearningOutcome LearnFromLap(
        CompiledTrack track,
        VehicleProfile vehicle,
        PlannedTrajectory baselineTrajectory,
        RecordedLap lap,
        LearnedTrajectoryProfile? existingProfile)
    {
        var circumstance = ClassifyCircumstance(lap.SurfaceCondition, lap.HadTraffic, lap.AverageTyreCondition);
        var profile = existingProfile is not null &&
                      existingProfile.GeometryHash == track.GeometryHash &&
                      existingProfile.VehicleProfileId == vehicle.Id &&
                      existingProfile.Circumstance == circumstance
            ? existingProfile
            : CreateSeedProfile(track, vehicle, baselineTrajectory, circumstance);

        // Strict validity guardrails: never learn from off-track shortcuts, collisions, or broken laps!
        if (!lap.IsCleanLap || lap.HadOffTrack || lap.HadCollision || lap.Samples.Count < 16 || lap.LapTimeSeconds <= 4.0)
        {
            var reason = lap.RejectionReason
                ?? (lap.HadCollision ? "wheel-to-wheel contact"
                    : lap.HadOffTrack ? "off-track excursion"
                    : "insufficient clean samples");
            var rejected = profile with
            {
                RejectedLapsCount = profile.RejectedLapsCount + 1,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            return new LapLearningOutcome(
                Accepted: false,
                NewBestRealizedLap: false,
                CornersImproved: 0,
                Circumstance: circumstance,
                StatusMessage: $"Lap {lap.LapNumber} ignored ({reason}).",
                Profile: rejected);
        }

        var totalL = Math.Max(50.0, track.LengthMeters);
        var baseSamples = baselineTrajectory.Samples;
        var currentSamples = profile.LearnedTrajectory.Samples.Count == baseSamples.Count
            ? profile.LearnedTrajectory.Samples
            : baseSamples;
        var n = currentSamples.Count;
        if (n < 8)
        {
            return new LapLearningOutcome(false, false, 0, circumstance, "Trajectory grid too coarse.", profile);
        }

        // 1. Resample the driven 120 Hz lap onto the exact periodic station grid of PlannedTrajectory
        var drivenSamples = ResampleDrivenLapToGrid(track, baseSamples, lap.Samples, totalL);

        // 2. Level 1: Update overall Best Realized Clean Lap
        var isNewBest = profile.BestRealizedLapSeconds <= 0.0 || lap.LapTimeSeconds < profile.BestRealizedLapSeconds - 1e-4;
        var bestLapTime = isNewBest ? lap.LapTimeSeconds : profile.BestRealizedLapSeconds;
        var bestRealizedSamples = isNewBest ? drivenSamples : profile.BestRealizedLapSamples;

        // 3. Level 2: Evaluate each corner window (entry -> apex -> full exit straight!)
        var windows = BuildCornerWindows(track, totalL);
        var insightMap = profile.CornerInsights.ToDictionary(c => c.CornerNumber);

        var nextAlpha = new double[n];
        var nextSpeed = new double[n];
        var nextThrottle = new double[n];
        var nextBrake = new double[n];
        var nextUtil = new double[n];

        for (var i = 0; i < n; i++)
        {
            nextAlpha[i] = currentSamples[i].LateralOffsetMeters;
            nextSpeed[i] = currentSamples[i].TargetSpeedMps;
            nextThrottle[i] = currentSamples[i].ThrottleDemand;
            nextBrake[i] = currentSamples[i].BrakeDemand;
            nextUtil[i] = currentSamples[i].FrictionUtilization;
        }

        var cornersImproved = 0;
        var firstCleanLap = profile.CleanLapsAnalyzed == 0;
        var halfCar = vehicle.BodyWidthMeters * 0.5 + 0.30;
        var bestWinMsg = string.Empty;
        var bestWinGain = 0.0;

        foreach (var win in windows)
        {
            var drivenMetrics = MeasureWindow(drivenSamples, lap.Samples, win, totalL, lap.LapTimeSeconds);
            var baseMetrics = MeasureBaselineWindow(baseSamples, win, totalL);

            if (drivenMetrics.SegmentTimeSeconds <= 0.2)
                continue;

            var hasPrev = insightMap.TryGetValue(win.CornerNumber, out var prev);
            var prevBestTime = hasPrev ? prev!.BestSegmentTimeSeconds : double.MaxValue;

            // Accept improvement strictly when real corner+straight elapsed time beats previous best clean run!
            var improved = !hasPrev || drivenMetrics.SegmentTimeSeconds < prevBestTime - 0.005;
            if (improved)
            {
                var baselineRefTime = hasPrev ? prev!.BaselineSegmentTimeSeconds : drivenMetrics.SegmentTimeSeconds;
                var deltaSec = drivenMetrics.SegmentTimeSeconds - baselineRefTime;
                var brakeShift = drivenMetrics.BrakeStartS.HasValue && baseMetrics.BrakeStartS.HasValue
                    ? SignedForwardDelta(baseMetrics.BrakeStartS.Value, drivenMetrics.BrakeStartS.Value, totalL)
                    : 0.0;

                var summary = BuildCornerInsightSummary(
                    win.CornerName,
                    drivenMetrics.ApexOffsetMeters - baseMetrics.ApexOffsetMeters,
                    brakeShift,
                    drivenMetrics.ExitSpeedMps - baseMetrics.ExitSpeedMps,
                    deltaSec);

                insightMap[win.CornerNumber] = new LearnedCornerInsight(
                    CornerNumber: win.CornerNumber,
                    CornerName: win.CornerName,
                    EntrySMeters: win.StartS,
                    ApexSMeters: win.ApexS,
                    ExitSMeters: win.EndS,
                    BaselineSegmentTimeSeconds: baselineRefTime,
                    BestSegmentTimeSeconds: drivenMetrics.SegmentTimeSeconds,
                    TimeDeltaSeconds: deltaSec,
                    BaselineApexOffsetMeters: baseMetrics.ApexOffsetMeters,
                    ApexLateralOffsetMeters: drivenMetrics.ApexOffsetMeters,
                    BrakePointShiftMeters: brakeShift,
                    EntrySpeedMps: drivenMetrics.EntrySpeedMps,
                    ApexSpeedMps: drivenMetrics.ApexSpeedMps,
                    ExitSpeedMps: drivenMetrics.ExitSpeedMps,
                    PeakSlipDegrees: drivenMetrics.PeakSlipDegrees,
                    Summary: summary,
                    LearnedFromDriver: lap.DriverName,
                    LearnedAtUtc: DateTimeOffset.UtcNow);

                // Blend the winning real trajectory into the learned line (skip blend on initial seed unless faster than theoretical!)
                var shouldBlendPath = !firstCleanLap || drivenMetrics.SegmentTimeSeconds < baseMetrics.SegmentTimeSeconds;
                if (shouldBlendPath)
                {
                    var blendStrength = firstCleanLap ? 0.55 : 0.72;
                    BlendWindowSamples(
                        track,
                        baseSamples,
                        drivenSamples,
                        win,
                        totalL,
                        halfCar,
                        blendStrength,
                        nextAlpha,
                        nextSpeed,
                        nextThrottle,
                        nextBrake,
                        nextUtil);

                    if (!firstCleanLap)
                    {
                        cornersImproved++;
                        var gain = prevBestTime - drivenMetrics.SegmentTimeSeconds;
                        if (gain > bestWinGain)
                        {
                            bestWinGain = gain;
                            bestWinMsg = $"{win.CornerName} (−{gain:0.00}s)";
                        }
                    }
                }
            }
        }

        // Smooth & rebuild C² periodic learned trajectory whenever any corner updated
        var updatedTrajectory = profile.LearnedTrajectory;
        if (cornersImproved > 0 || (firstCleanLap && isNewBest))
        {
            SmoothAndClampAlpha(track, baseSamples, nextAlpha, halfCar, totalL);
            updatedTrajectory = RebuildLearnedTrajectory(
                track,
                baselineTrajectory,
                nextAlpha,
                nextSpeed,
                nextThrottle,
                nextBrake,
                nextUtil,
                circumstance,
                profile.CleanLapsAnalyzed + 1,
                profile.AcceptedCornerUpdates + cornersImproved,
                bestLapTime);
        }

        var sortedInsights = insightMap.Values.OrderBy(i => i.CornerNumber).ToArray();
        var compositeLap = sortedInsights.Length > 0
            ? sortedInsights.Sum(i => i.BestSegmentTimeSeconds)
            : bestLapTime;
        if (bestLapTime > 0 && compositeLap > bestLapTime)
            compositeLap = bestLapTime;

        var statusMsg = cornersImproved > 0
            ? $"Learned {cornersImproved} corner(s): {bestWinMsg} · Composite {compositeLap:0.000}s ({circumstance})"
            : isNewBest
                ? $"New Best Realized Lap: {bestLapTime:0.000}s ({circumstance}, {lap.DriverName})"
                : $"Clean lap {lap.LapNumber} ({lap.LapTimeSeconds:0.000}s) analyzed — existing line held fastest.";

        var updatedProfile = profile with
        {
            BestRealizedLapSeconds = bestLapTime,
            CompositeBestLapSeconds = compositeLap,
            CleanLapsAnalyzed = profile.CleanLapsAnalyzed + 1,
            AcceptedCornerUpdates = profile.AcceptedCornerUpdates + cornersImproved,
            LastLearnedDriver = lap.DriverName,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            LearnedTrajectory = updatedTrajectory,
            BestRealizedLapSamples = bestRealizedSamples,
            CornerInsights = sortedInsights
        };

        return new LapLearningOutcome(
            Accepted: true,
            NewBestRealizedLap: isNewBest,
            CornersImproved: cornersImproved,
            Circumstance: circumstance,
            StatusMessage: statusMsg,
            Profile: updatedProfile);
    }

    /// <summary>
    /// Level 3: Records a validated clean off-line passing arc from Race Mode so tactical AI
    /// learns which overtaking side reliably holds grip &amp; speed at each corner.
    /// </summary>
    public static LearnedTrajectoryProfile RecordCleanPassingArc(
        CompiledTrack track,
        LearnedTrajectoryProfile profile,
        double passSMeters,
        TrackSide side,
        double lateralOffsetMeters,
        double achievedSpeedMps)
    {
        var totalL = Math.Max(50.0, track.LengthMeters);
        var windows = BuildCornerWindows(track, totalL);
        var win = windows.FirstOrDefault(w => IsInsideWindow(passSMeters, w, totalL));
        if (win.CornerNumber == 0 && windows.Count > 0)
            win = windows[0];

        var list = profile.PassingArcs.ToList();
        var idx = list.FindIndex(a => a.CornerNumber == win.CornerNumber && a.PreferredSide == side);
        if (idx >= 0)
        {
            var prev = list[idx];
            var count = prev.CleanPassCount + 1;
            list[idx] = prev with
            {
                AverageLateralOffsetMeters = (prev.AverageLateralOffsetMeters * prev.CleanPassCount + lateralOffsetMeters) / count,
                AchievedSpeedMps = Math.Max(prev.AchievedSpeedMps, achievedSpeedMps),
                CleanPassCount = count,
                LastValidatedUtc = DateTimeOffset.UtcNow
            };
        }
        else
        {
            list.Add(new LearnedPassingArc(
                CornerNumber: win.CornerNumber,
                CornerName: win.CornerName,
                StartSMeters: win.StartS,
                EndSMeters: win.EndS,
                PreferredSide: side,
                AverageLateralOffsetMeters: lateralOffsetMeters,
                AchievedSpeedMps: achievedSpeedMps,
                CleanPassCount: 1,
                LastValidatedUtc: DateTimeOffset.UtcNow));
        }

        return profile with
        {
            PassingArcs = list,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
    }

    /// <summary>
    /// Generates safe, legal structured line exploration offsets for Auto-Learn laps
    /// (varying entry/apex lateral offset and braking buffer within honest track limits).
    /// </summary>
    public static LapCornerVariation ComputeAutoLearnExploration(
        CompiledTrack track,
        double sMeters,
        int lapNumber,
        int seed)
    {
        // Lap 1 runs exact baseline benchmark; laps 2+ explore structured legal perturbations per corner!
        if (lapNumber <= 1)
            return new LapCornerVariation(0.0, 1.0, 0.0);

        var totalL = Math.Max(50.0, track.LengthMeters);
        var windows = BuildCornerWindows(track, totalL);
        var cornerIdx = 0;
        for (var i = 0; i < windows.Count; i++)
        {
            if (IsInsideWindow(sMeters, windows[i], totalL))
            {
                cornerIdx = i;
                break;
            }
        }

        // Deterministic quasi-orthogonal exploration cycle across laps (wider/tighter apex, earlier/later brake)
        var cycle = (lapNumber + cornerIdx * 3 + Math.Abs(seed % 7)) % 6;
        return cycle switch
        {
            0 => new LapCornerVariation(BrakingShiftMeters: -3.0, CornerSpeedScale: 1.00, LateralAimMeters: +0.75),
            1 => new LapCornerVariation(BrakingShiftMeters: -2.0, CornerSpeedScale: 1.00, LateralAimMeters: -0.75),
            2 => new LapCornerVariation(BrakingShiftMeters: +2.5, CornerSpeedScale: 1.00, LateralAimMeters: +0.45),
            3 => new LapCornerVariation(BrakingShiftMeters: +2.5, CornerSpeedScale: 1.00, LateralAimMeters: -0.45),
            4 => new LapCornerVariation(BrakingShiftMeters: -4.5, CornerSpeedScale: 1.00, LateralAimMeters: +0.35),
            _ => new LapCornerVariation(BrakingShiftMeters: 0.0, CornerSpeedScale: 1.00, LateralAimMeters: 0.0)
        };
    }

    private static List<CornerWindow> BuildCornerWindows(CompiledTrack track, double totalL)
    {
        var corners = track.CornerLabels
            .OrderBy(c => c.ActiveSMeters)
            .ToList();

        if (corners.Count == 0)
        {
            // Fallback to 4 equal segments for ovals / unlabeled tracks
            var segLen = totalL / 4.0;
            return
            [
                new CornerWindow(1, "S1-A", 0, segLen * 0.5, segLen, false),
                new CornerWindow(2, "S1-B", segLen, segLen * 1.5, segLen * 2, false),
                new CornerWindow(3, "S2-A", segLen * 2, segLen * 2.5, segLen * 3, false),
                new CornerWindow(4, "S3-A", segLen * 3, segLen * 3.5, totalL, false)
            ];
        }

        var windows = new List<CornerWindow>(corners.Count);
        var entries = new double[corners.Count];

        for (var i = 0; i < corners.Count; i++)
        {
            var prevApex = corners[(i - 1 + corners.Count) % corners.Count].ActiveSMeters;
            var currApex = corners[i].ActiveSMeters;
            var gapFromPrev = ForwardDistance(prevApex, currApex, totalL);
            // Start window up to 55 m before the corner apex (or half the gap from previous apex),
            // and end at the next corner's entry so the ENTIRE exit straight is scored with this corner!
            var leadIn = Math.Min(55.0, gapFromPrev * 0.45);
            entries[i] = WrapS(currApex - leadIn, totalL);
        }

        for (var i = 0; i < corners.Count; i++)
        {
            var startS = entries[i];
            var endS = entries[(i + 1) % corners.Count];
            var wraps = endS < startS;
            var name = $"T{corners[i].ActiveNumber}";
            windows.Add(new CornerWindow(corners[i].ActiveNumber, name, startS, corners[i].ActiveSMeters, endS, wraps));
        }

        return windows;
    }

    private static TrajectorySample[] ResampleDrivenLapToGrid(
        CompiledTrack track,
        IReadOnlyList<TrajectorySample> baseGrid,
        IReadOnlyList<TelemetryPoint> lapSamples,
        double totalL)
    {
        var n = baseGrid.Count;
        var res = new TrajectorySample[n];

        for (var i = 0; i < n; i++)
        {
            var s = baseGrid[i].SMeters;
            var pt = InterpolateTelemetryAtS(lapSamples, s, totalL);
            var trk = SampleTrackAtS(track, s, totalL);
            var pos = trk.PositionMeters + trk.LeftNormal * pt.LateralOffsetMeters;

            res[i] = new TrajectorySample(
                SMeters: s,
                LateralOffsetMeters: pt.LateralOffsetMeters,
                PositionMeters: pos,
                HeadingRadians: pt.HeadingRadians,
                CurvatureInvMeters: baseGrid[i].CurvatureInvMeters,
                TargetSpeedMps: Math.Max(3.0, pt.SpeedMps),
                TargetAxMps2: pt.AxMps2,
                TargetAyMps2: pt.AyMps2,
                ThrottleDemand: pt.Throttle,
                BrakeDemand: pt.Brake,
                FrictionUtilization: pt.TyreUtilization);
        }

        return res;
    }

    private readonly record struct WindowMetrics(
        double SegmentTimeSeconds,
        double EntrySpeedMps,
        double ApexSpeedMps,
        double ExitSpeedMps,
        double ApexOffsetMeters,
        double? BrakeStartS,
        double PeakSlipDegrees);

    private static WindowMetrics MeasureWindow(
        IReadOnlyList<TrajectorySample> gridSamples,
        IReadOnlyList<TelemetryPoint> rawSamples,
        CornerWindow win,
        double totalL,
        double fullLapTime)
    {
        var n = gridSamples.Count;
        var segTime = 0.0;
        var minSpeed = double.MaxValue;
        var apexOffset = 0.0;
        double? brakeStart = null;

        for (var i = 0; i < n; i++)
        {
            var a = gridSamples[i];
            if (!IsInsideWindow(a.SMeters, win, totalL))
                continue;

            var b = gridSamples[(i + 1) % n];
            var ds = ForwardDistance(a.SMeters, b.SMeters, totalL);
            var vAvg = Math.Max(3.0, 0.5 * (a.TargetSpeedMps + b.TargetSpeedMps));
            segTime += ds / vAvg;

            if (a.TargetSpeedMps < minSpeed)
            {
                minSpeed = a.TargetSpeedMps;
                apexOffset = a.LateralOffsetMeters;
            }

            if (!brakeStart.HasValue && a.BrakeDemand >= 0.25)
                brakeStart = a.SMeters;
        }

        var entryPt = InterpolateTelemetryAtS(rawSamples, win.StartS, totalL);
        var exitPt = InterpolateTelemetryAtS(rawSamples, WrapS(win.EndS - 4.0, totalL), totalL);

        var peakSlipRad = 0.0;
        for (var i = 0; i < rawSamples.Count; i++)
        {
            if (IsInsideWindow(rawSamples[i].SMeters, win, totalL))
            {
                var absSlip = Math.Abs(rawSamples[i].SlipAngleRad);
                if (absSlip > peakSlipRad) peakSlipRad = absSlip;
            }
        }

        // Guard against bad integration on sparse laps
        if (segTime <= 0.1 || segTime > fullLapTime * 1.1)
            segTime = Math.Max(0.25, segTime);

        return new WindowMetrics(
            SegmentTimeSeconds: segTime,
            EntrySpeedMps: entryPt.SpeedMps,
            ApexSpeedMps: minSpeed < double.MaxValue ? minSpeed : entryPt.SpeedMps,
            ExitSpeedMps: exitPt.SpeedMps,
            ApexOffsetMeters: apexOffset,
            BrakeStartS: brakeStart,
            PeakSlipDegrees: peakSlipRad * (180.0 / Math.PI));
    }

    private static WindowMetrics MeasureBaselineWindow(
        IReadOnlyList<TrajectorySample> baseSamples,
        CornerWindow win,
        double totalL)
    {
        var n = baseSamples.Count;
        var segTime = 0.0;
        var minSpeed = double.MaxValue;
        var apexOffset = 0.0;
        var entrySpeed = 0.0;
        var exitSpeed = 0.0;
        var seenFirst = false;
        double? brakeStart = null;

        for (var i = 0; i < n; i++)
        {
            var a = baseSamples[i];
            if (!IsInsideWindow(a.SMeters, win, totalL))
                continue;

            if (!seenFirst)
            {
                entrySpeed = a.TargetSpeedMps;
                seenFirst = true;
            }

            exitSpeed = a.TargetSpeedMps;
            var b = baseSamples[(i + 1) % n];
            var ds = ForwardDistance(a.SMeters, b.SMeters, totalL);
            var vAvg = Math.Max(3.0, 0.5 * (a.TargetSpeedMps + b.TargetSpeedMps));
            segTime += ds / vAvg;

            if (a.TargetSpeedMps < minSpeed)
            {
                minSpeed = a.TargetSpeedMps;
                apexOffset = a.LateralOffsetMeters;
            }

            if (!brakeStart.HasValue && a.BrakeDemand >= 0.25)
                brakeStart = a.SMeters;
        }

        return new WindowMetrics(
            SegmentTimeSeconds: segTime,
            EntrySpeedMps: entrySpeed,
            ApexSpeedMps: minSpeed < double.MaxValue ? minSpeed : entrySpeed,
            ExitSpeedMps: exitSpeed,
            ApexOffsetMeters: apexOffset,
            BrakeStartS: brakeStart,
            PeakSlipDegrees: 0.0);
    }

    private static void BlendWindowSamples(
        CompiledTrack track,
        IReadOnlyList<TrajectorySample> baseSamples,
        IReadOnlyList<TrajectorySample> drivenSamples,
        CornerWindow win,
        double totalL,
        double halfCar,
        double maxWeight,
        double[] nextAlpha,
        double[] nextSpeed,
        double[] nextThrottle,
        double[] nextBrake,
        double[] nextUtil)
    {
        var winLen = Math.Max(10.0, ForwardDistance(win.StartS, win.EndS, totalL));
        for (var i = 0; i < drivenSamples.Count; i++)
        {
            var s = drivenSamples[i].SMeters;
            if (!IsInsideWindow(s, win, totalL))
                continue;

            var rel = ForwardDistance(win.StartS, s, totalL) / winLen;
            // Smooth cosine taper at entry/exit 15% edges so adjacent corners connect C^1 seamlessly
            var taper = rel < 0.15
                ? 0.5 * (1.0 - Math.Cos(Math.PI * (rel / 0.15)))
                : rel > 0.85
                    ? 0.5 * (1.0 - Math.Cos(Math.PI * ((1.0 - rel) / 0.15)))
                    : 1.0;

            var w = maxWeight * taper;
            var trk = SampleTrackAtS(track, s, totalL);
            var minOff = -(trk.RightHalfWidthMeters - halfCar);
            var maxOff = trk.LeftHalfWidthMeters - halfCar;
            var safeDrivenAlpha = Math.Clamp(drivenSamples[i].LateralOffsetMeters, minOff, maxOff);

            nextAlpha[i] = nextAlpha[i] * (1.0 - w) + safeDrivenAlpha * w;

            // Keep target speed physically bounded against theoretical baseline so noise never creates impossible spikes
            var boundedSpeed = Math.Clamp(
                drivenSamples[i].TargetSpeedMps,
                baseSamples[i].TargetSpeedMps * 0.72,
                baseSamples[i].TargetSpeedMps * 1.04);
            nextSpeed[i] = nextSpeed[i] * (1.0 - w * 0.60) + boundedSpeed * (w * 0.60);
            nextThrottle[i] = nextThrottle[i] * (1.0 - w * 0.5) + drivenSamples[i].ThrottleDemand * (w * 0.5);
            nextBrake[i] = nextBrake[i] * (1.0 - w * 0.5) + drivenSamples[i].BrakeDemand * (w * 0.5);
            nextUtil[i] = nextUtil[i] * (1.0 - w * 0.5) + drivenSamples[i].FrictionUtilization * (w * 0.5);
        }
    }

    private static void SmoothAndClampAlpha(
        CompiledTrack track,
        IReadOnlyList<TrajectorySample> baseSamples,
        double[] alpha,
        double halfCar,
        double totalL)
    {
        var n = alpha.Length;
        var tmp = new double[n];

        // 2 passes of periodic [1, 4, 6, 4, 1]/16 binomial C² smoothing
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < n; i++)
            {
                var m2 = alpha[(i - 2 + n) % n];
                var m1 = alpha[(i - 1 + n) % n];
                var c0 = alpha[i];
                var p1 = alpha[(i + 1) % n];
                var p2 = alpha[(i + 2) % n];
                tmp[i] = (m2 + 4.0 * m1 + 6.0 * c0 + 4.0 * p1 + p2) / 16.0;
            }

            for (var i = 0; i < n; i++)
            {
                var trk = SampleTrackAtS(track, baseSamples[i].SMeters, totalL);
                var minOff = -(trk.RightHalfWidthMeters - halfCar);
                var maxOff = trk.LeftHalfWidthMeters - halfCar;
                alpha[i] = Math.Clamp(tmp[i], minOff, maxOff);
            }
        }
    }

    private static PlannedTrajectory RebuildLearnedTrajectory(
        CompiledTrack track,
        PlannedTrajectory baseline,
        double[] alpha,
        double[] speed,
        double[] throttle,
        double[] brake,
        double[] util,
        TrajectoryCircumstance circumstance,
        int cleanLaps,
        int acceptedUpdates,
        double bestRealizedLapSec)
    {
        var totalL = Math.Max(50.0, track.LengthMeters);
        var n = alpha.Length;
        var positions = new Vec2[n];
        for (var i = 0; i < n; i++)
        {
            var trk = SampleTrackAtS(track, baseline.Samples[i].SMeters, totalL);
            positions[i] = trk.PositionMeters + trk.LeftNormal * alpha[i];
        }

        var samples = new List<TrajectorySample>(n);
        var integratedTime = 0.0;
        var topSpeed = 0.0;
        var minSpeed = double.MaxValue;
        var peakKappa = 0.0;

        for (var i = 0; i < n; i++)
        {
            var pPrev = positions[(i - 1 + n) % n];
            var pCurr = positions[i];
            var pNext = positions[(i + 1) % n];

            var v1 = pCurr - pPrev;
            var v2 = pNext - pCurr;
            var chord = pNext - pPrev;
            var heading = Math.Atan2(chord.Y, chord.X);

            var l1 = Math.Max(0.1, v1.Length);
            var l2 = Math.Max(0.1, v2.Length);
            var dTheta = WrapAngle(Math.Atan2(v2.Y, v2.X) - Math.Atan2(v1.Y, v1.X));
            var kappa = Math.Clamp(dTheta / (0.5 * (l1 + l2)), -0.35, 0.35);

            var vCurr = Math.Max(3.0, speed[i]);
            var vNext = Math.Max(3.0, speed[(i + 1) % n]);
            var ds = Math.Max(0.1, l2);
            var ax = (vNext * vNext - vCurr * vCurr) / (2.0 * ds);
            var ay = vCurr * vCurr * kappa;

            integratedTime += ds / (0.5 * (vCurr + vNext));
            if (vCurr > topSpeed) topSpeed = vCurr;
            if (vCurr < minSpeed) minSpeed = vCurr;
            if (Math.Abs(kappa) > peakKappa) peakKappa = Math.Abs(kappa);

            samples.Add(new TrajectorySample(
                SMeters: baseline.Samples[i].SMeters,
                LateralOffsetMeters: alpha[i],
                PositionMeters: pCurr,
                HeadingRadians: heading,
                CurvatureInvMeters: kappa,
                TargetSpeedMps: vCurr,
                TargetAxMps2: ax,
                TargetAyMps2: ay,
                ThrottleDemand: throttle[i],
                BrakeDemand: brake[i],
                FrictionUtilization: util[i]));
        }

        var g0 = UnitConversions.StandardGravityMps2;
        var peakLatG = samples.Max(s => Math.Abs(s.TargetAyMps2)) / g0;
        var peakBrkG = samples.Max(s => s.TargetAxMps2 < 0 ? -s.TargetAxMps2 : 0.0) / g0;
        var peakAccG = samples.Max(s => s.TargetAxMps2 > 0 ? s.TargetAxMps2 : 0.0) / g0;

        // Refresh braking & apex markers directly on the learned trajectory geometry
        var brakingMarkers = new List<BrakingMarker>();
        var inBrake = false;
        var brakeStartIdx = 0;
        for (var i = 0; i < n; i++)
        {
            if (!inBrake && samples[i].BrakeDemand >= 0.30)
            {
                inBrake = true;
                brakeStartIdx = i;
            }
            else if (inBrake && (samples[i].BrakeDemand < 0.15 || i == n - 1))
            {
                inBrake = false;
                var dist = ForwardDistance(samples[brakeStartIdx].SMeters, samples[i].SMeters, totalL);
                if (dist >= 10.0)
                {
                    brakingMarkers.Add(new BrakingMarker(
                        SMeters: samples[brakeStartIdx].SMeters,
                        PositionMeters: samples[brakeStartIdx].PositionMeters,
                        EntrySpeedMps: samples[brakeStartIdx].TargetSpeedMps,
                        ApexSpeedMps: samples[i].TargetSpeedMps,
                        BrakingDistanceMeters: dist));
                }
            }
        }

        var apexMarkers = new List<ApexMarker>();
        foreach (var corner in track.CornerLabels)
        {
            var bestIdx = 0;
            var bestDist = double.MaxValue;
            for (var i = 0; i < n; i++)
            {
                var d = Math.Abs(SignedForwardDelta(corner.ActiveSMeters, samples[i].SMeters, totalL));
                if (d < bestDist) { bestDist = d; bestIdx = i; }
            }
            var apx = samples[bestIdx];
            apexMarkers.Add(new ApexMarker(
                SMeters: apx.SMeters,
                PositionMeters: apx.PositionMeters,
                SpeedMps: apx.TargetSpeedMps,
                LateralOffsetMeters: apx.LateralOffsetMeters,
                CurvatureInvMeters: apx.CurvatureInvMeters,
                CornerName: corner.Name));
        }

        var s1End = track.SectorZones.Count >= 1 ? track.SectorZones[0].EndSMeters : totalL / 3.0;
        var s2End = track.SectorZones.Count >= 2 ? track.SectorZones[1].EndSMeters : totalL * (2.0 / 3.0);
        double t1 = 0, t2 = 0, t3 = 0;
        for (var i = 0; i < n; i++)
        {
            var a = samples[i];
            var b = samples[(i + 1) % n];
            var ds = ForwardDistance(a.SMeters, b.SMeters, totalL);
            var dtSeg = ds / Math.Max(3.0, 0.5 * (a.TargetSpeedMps + b.TargetSpeedMps));
            if (a.SMeters < s1End) t1 += dtSeg;
            else if (a.SMeters < s2End) t2 += dtSeg;
            else t3 += dtSeg;
        }

        return new PlannedTrajectory
        {
            GeometryHash = baseline.GeometryHash,
            VehicleProfileId = baseline.VehicleProfileId,
            Objective = RacingLineObjective.EmpiricalLearned,
            Strategy = baseline.Strategy,
            SolverVersion = "empirical-ilc-v1",
            PredictedLapTimeSeconds = bestRealizedLapSec > 0 ? bestRealizedLapSec : integratedTime,
            SectorTimesSeconds = [t1, t2, t3],
            TopSpeedMps = topSpeed,
            MinCornerSpeedMps = minSpeed < double.MaxValue ? minSpeed : 0.0,
            PeakLateralG = peakLatG,
            PeakBrakingG = peakBrkG,
            PeakAccelG = peakAccG,
            PeakCurvatureInvMeters = peakKappa,
            IsFallback = false,
            Samples = samples,
            BrakingMarkers = brakingMarkers,
            ApexMarkers = apexMarkers,
            Diagnostics =
            [
                $"Empirical closed-loop learned trajectory ({circumstance}): {cleanLaps} clean laps, {acceptedUpdates} corner updates."
            ]
        };
    }

    private static PlannedTrajectory CloneAsEmpirical(PlannedTrajectory src, string note) =>
        new()
        {
            GeometryHash = src.GeometryHash,
            VehicleProfileId = src.VehicleProfileId,
            Objective = RacingLineObjective.EmpiricalLearned,
            Strategy = src.Strategy,
            SolverVersion = "empirical-ilc-v1",
            PredictedLapTimeSeconds = src.PredictedLapTimeSeconds,
            SectorTimesSeconds = src.SectorTimesSeconds,
            TopSpeedMps = src.TopSpeedMps,
            MinCornerSpeedMps = src.MinCornerSpeedMps,
            PeakLateralG = src.PeakLateralG,
            PeakBrakingG = src.PeakBrakingG,
            PeakAccelG = src.PeakAccelG,
            PeakCurvatureInvMeters = src.PeakCurvatureInvMeters,
            IsFallback = src.IsFallback,
            Samples = src.Samples,
            BrakingMarkers = src.BrakingMarkers,
            ApexMarkers = src.ApexMarkers,
            Diagnostics = [note]
        };

    private static string BuildCornerInsightSummary(
        string cornerName,
        double apexOffsetDeltaMeters,
        double brakeShiftMeters,
        double exitSpeedDeltaMps,
        double timeDeltaSec)
    {
        var parts = new List<string>(3);
        if (Math.Abs(apexOffsetDeltaMeters) >= 0.18)
        {
            var side = apexOffsetDeltaMeters > 0 ? "left" : "right";
            parts.Add($"{Math.Abs(apexOffsetDeltaMeters):0.0}m {side}");
        }
        if (Math.Abs(brakeShiftMeters) >= 1.5)
        {
            parts.Add(brakeShiftMeters < 0
                ? $"braked {Math.Abs(brakeShiftMeters):0}m earlier"
                : $"braked {brakeShiftMeters:0}m later");
        }
        var exitKmh = UnitConversions.MpsToKmh(exitSpeedDeltaMps);
        if (Math.Abs(exitKmh) >= 1.5)
        {
            parts.Add($"{exitKmh:+0;-0} km/h exit");
        }

        if (parts.Count == 0)
            parts.Add("smoother mid-corner roll");

        var deltaStr = timeDeltaSec <= -0.005 ? $"({timeDeltaSec:0.00}s)" : "(baseline)";
        return $"{cornerName}: {string.Join(", ", parts)} {deltaStr}";
    }

    private static TelemetryPoint InterpolateTelemetryAtS(IReadOnlyList<TelemetryPoint> pts, double s, double totalL)
    {
        if (pts.Count == 1) return pts[0];

        var bestIdx = 0;
        var bestAbs = double.MaxValue;
        for (var i = 0; i < pts.Count; i++)
        {
            var d = Math.Abs(SignedForwardDelta(pts[i].SMeters, s, totalL));
            if (d < bestAbs)
            {
                bestAbs = d;
                bestIdx = i;
            }
        }

        var nextIdx = (bestIdx + 1) % pts.Count;
        var a = pts[bestIdx];
        var b = pts[nextIdx];
        var span = ForwardDistance(a.SMeters, b.SMeters, totalL);
        var rel = ForwardDistance(a.SMeters, s, totalL);
        var t = span > 0.2 && rel <= span ? Math.Clamp(rel / span, 0.0, 1.0) : 0.0;

        return new TelemetryPoint(
            SMeters: s,
            LapTimeSec: a.LapTimeSec + (b.LapTimeSec - a.LapTimeSec) * t,
            SpeedMps: a.SpeedMps + (b.SpeedMps - a.SpeedMps) * t,
            Throttle: a.Throttle + (b.Throttle - a.Throttle) * t,
            Brake: a.Brake + (b.Brake - a.Brake) * t,
            AxMps2: a.AxMps2 + (b.AxMps2 - a.AxMps2) * t,
            AyMps2: a.AyMps2 + (b.AyMps2 - a.AyMps2) * t,
            TyreUtilization: a.TyreUtilization + (b.TyreUtilization - a.TyreUtilization) * t,
            LateralOffsetMeters: a.LateralOffsetMeters + (b.LateralOffsetMeters - a.LateralOffsetMeters) * t,
            Gear: a.Gear,
            EngineRpm: a.EngineRpm + (b.EngineRpm - a.EngineRpm) * t,
            X: a.X + (b.X - a.X) * t,
            Y: a.Y + (b.Y - a.Y) * t,
            HeadingRadians: a.HeadingRadians + WrapAngle(b.HeadingRadians - a.HeadingRadians) * t,
            SteerRadians: a.SteerRadians + (b.SteerRadians - a.SteerRadians) * t,
            SlipAngleRad: a.SlipAngleRad + (b.SlipAngleRad - a.SlipAngleRad) * t,
            Surface: a.Surface);
    }

    private static TrackSample SampleTrackAtS(CompiledTrack track, double s, double totalL)
    {
        var count = track.Samples.Count;
        var wrapped = WrapS(s, totalL);
        var idx = Math.Clamp((int)Math.Floor(wrapped / totalL * count) % count, 0, count - 1);
        return track.Samples[idx];
    }

    private static bool IsInsideWindow(double s, CornerWindow win, double totalL)
    {
        var w = WrapS(s, totalL);
        return win.WrapsAround
            ? (w >= win.StartS || w < win.EndS)
            : (w >= win.StartS && w < win.EndS);
    }

    private static double ForwardDistance(double fromS, double toS, double totalL)
    {
        var d = toS - fromS;
        if (d < 0) d += totalL;
        return d;
    }

    private static double SignedForwardDelta(double fromS, double toS, double totalL)
    {
        var d = toS - fromS;
        if (d > totalL * 0.5) d -= totalL;
        if (d < -totalL * 0.5) d += totalL;
        return d;
    }

    private static double WrapS(double s, double totalL)
    {
        var r = s % totalL;
        return r < 0 ? r + totalL : r;
    }

    private static double WrapAngle(double angle)
    {
        while (angle > Math.PI) angle -= 2.0 * Math.PI;
        while (angle < -Math.PI) angle += 2.0 * Math.PI;
        return angle;
    }
}
