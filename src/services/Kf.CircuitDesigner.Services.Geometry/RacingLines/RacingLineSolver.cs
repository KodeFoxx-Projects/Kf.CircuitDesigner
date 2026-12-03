using System.Diagnostics;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared;

namespace Kf.CircuitDesigner.Services.Geometry.RacingLines;

/// <summary>
/// Full 3-stage racing-line optimizer:
/// 1. Stage 1: Closed periodic C² minimum-curvature QP (ADMM + SQP relinearization) inside exact vehicle corridors
/// 2. Stage 2: Combined-grip friction-ellipse velocity profile (banking + aero downforce + forward/backward sweeps)
/// 3. Stage 3: Smooth minimum-time refinement (discovering late apexes and linked-corner sacrifices)
/// </summary>
public sealed class RacingLineSolver : IRacingLineSolver
{
    public const string CurrentSolverVersion = "m3-qp-sqp-mintime-v1";

    public Result<RacingLineComparison> SolveComparison(
        CompiledTrack track,
        VehicleProfile vehicle,
        DriverStrategy strategy = DriverStrategy.Balanced)
    {
        if (track.Samples.Count < 8)
            return Result<RacingLineComparison>.Failure("insufficient_samples", "Compiled track has insufficient samples to compute racing lines.");

        var sw = Stopwatch.StartNew();
        var strategyProfile = DriverStrategyProfile.From(strategy);
        var corridor = TrackCorridorBuilder.Build(track, vehicle, strategyProfile);

        // 1. Centreline baseline
        var centerAlpha = new double[corridor.Count];
        var centerGeom = MinimumCurvatureQpSolver.EvaluatePath(corridor, centerAlpha);
        var centerProfile = VelocityProfileSolver.SolveFull(track, corridor, centerGeom, centerAlpha, vehicle, strategyProfile);
        var centerTrajectory = BuildTrajectory(
            track, corridor, centerGeom, centerAlpha, centerProfile,
            vehicle, RacingLineObjective.Centreline, strategy,
            isFallback: false,
            diagnostics: ["Centreline baseline with combined-grip velocity profile."]);

        // 2. Stage 1: Periodic C² Minimum-Curvature QP
        var (minCurvAlpha, minCurvGeom, qpConverged, qpResidual) = MinimumCurvatureQpSolver.Solve(corridor);
        var minCurvProfile = VelocityProfileSolver.SolveFull(track, corridor, minCurvGeom, minCurvAlpha, vehicle, strategyProfile);
        var minCurvDiagnostics = new List<string>
        {
            $"Periodic C² QP (N={corridor.Count}, residual={qpResidual:0.0000} m, converged={qpConverged}).",
            $"Peak |kappa| reduced from {centerProfile.PeakCurvatureInvMeters:0.0000} to {minCurvProfile.PeakCurvatureInvMeters:0.0000} m^-1."
        };
        var minCurvTrajectory = BuildTrajectory(
            track, corridor, minCurvGeom, minCurvAlpha, minCurvProfile,
            vehicle, RacingLineObjective.MinimumCurvature, strategy,
            isFallback: !qpConverged,
            diagnostics: minCurvDiagnostics);

        // 3. Stage 3: Smooth Minimum-Time Refinement starting from Minimum-Curvature QP
        var (minTimeAlpha, minTimeGeom, _, acceptedMoves) = MinimumTimeRefiner.Refine(
            corridor, minCurvAlpha, vehicle, strategyProfile);
        var minTimeProfile = VelocityProfileSolver.SolveFull(track, corridor, minTimeGeom, minTimeAlpha, vehicle, strategyProfile);

        // Strictly guarantee MinimumTime never regresses below MinimumCurvature
        PlannedTrajectory minTimeTrajectory;
        if (minTimeProfile.LapTimeSeconds <= minCurvProfile.LapTimeSeconds + 1e-6)
        {
            var timeGain = minCurvProfile.LapTimeSeconds - minTimeProfile.LapTimeSeconds;
            var minTimeDiagnostics = new List<string>
            {
                $"Time-optimal refinement accepted {acceptedMoves} smooth corner moves (gain {timeGain:0.000} s vs. Min-Curv, {centerProfile.LapTimeSeconds - minTimeProfile.LapTimeSeconds:0.000} s vs. Centreline)."
            };
            minTimeTrajectory = BuildTrajectory(
                track, corridor, minTimeGeom, minTimeAlpha, minTimeProfile,
                vehicle, RacingLineObjective.MinimumTime, strategy,
                isFallback: !qpConverged,
                diagnostics: minTimeDiagnostics);
        }
        else
        {
            minTimeTrajectory = BuildTrajectory(
                track, corridor, minCurvGeom, minCurvAlpha, minCurvProfile,
                vehicle, RacingLineObjective.MinimumTime, strategy,
                isFallback: !qpConverged,
                diagnostics: ["Minimum-curvature path was already time-optimal for this circuit and vehicle."]);
        }

        sw.Stop();
        return Result<RacingLineComparison>.Success(new RacingLineComparison(
            Centreline: centerTrajectory,
            MinimumCurvature: minCurvTrajectory,
            MinimumTime: minTimeTrajectory,
            SolveDurationMs: sw.Elapsed.TotalMilliseconds));
    }

    public Result<PlannedTrajectory> Solve(
        CompiledTrack track,
        VehicleProfile vehicle,
        RacingLineObjective objective = RacingLineObjective.MinimumTime,
        DriverStrategy strategy = DriverStrategy.Balanced)
    {
        var comp = SolveComparison(track, vehicle, strategy);
        if (comp.IsFailure)
            return Result<PlannedTrajectory>.Failure(comp.ErrorCode ?? "solver_failed", comp.ErrorMessage ?? "Racing line solve failed.");

        var selected = objective switch
        {
            RacingLineObjective.Centreline => comp.Value!.Centreline,
            RacingLineObjective.MinimumCurvature => comp.Value!.MinimumCurvature,
            _ => comp.Value!.MinimumTime
        };

        return Result<PlannedTrajectory>.Success(selected);
    }

    private static PlannedTrajectory BuildTrajectory(
        CompiledTrack track,
        TrackCorridor corridor,
        PathGeometry geom,
        double[] alpha,
        VelocityProfileResult profile,
        VehicleProfile vehicle,
        RacingLineObjective objective,
        DriverStrategy strategy,
        bool isFallback,
        IReadOnlyList<string> diagnostics)
    {
        var (brakingMarkers, apexMarkers) = VelocityProfileSolver.DetectMarkers(track, corridor, geom, alpha, profile);

        // Upsample 2x via smooth periodic Catmull-Rom interpolation so rendered & physics trajectories are silky smooth
        var n = corridor.Count;
        var samples = new List<TrajectorySample>(n * 2);

        for (var i = 0; i < n; i++)
        {
            var prev = (i - 1 + n) % n;
            var next = (i + 1) % n;
            var next2 = (i + 2) % n;

            samples.Add(new TrajectorySample(
                SMeters: corridor.S[i],
                LateralOffsetMeters: alpha[i],
                PositionMeters: geom.Positions[i],
                HeadingRadians: geom.Headings[i],
                CurvatureInvMeters: geom.Curvatures[i],
                TargetSpeedMps: profile.SpeedMps[i],
                TargetAxMps2: profile.AxMps2[i],
                TargetAyMps2: profile.AyMps2[i],
                ThrottleDemand: profile.ThrottleDemand[i],
                BrakeDemand: profile.BrakeDemand[i],
                FrictionUtilization: profile.FrictionUtilization[i]));

            // Midpoint sample (t = 0.5) using periodic Catmull-Rom spline for exact C¹ smoothness
            var midS = (corridor.S[i] + corridor.StepMeters * 0.5) % corridor.TotalLengthMeters;
            var midAlpha = CatmullRomHalf(alpha[prev], alpha[i], alpha[next], alpha[next2]);
            var midAlphaClamped = Math.Clamp(
                midAlpha,
                0.5 * (corridor.AlphaMin[i] + corridor.AlphaMin[next]),
                0.5 * (corridor.AlphaMax[i] + corridor.AlphaMax[next]));
            var midPos = new Core.Shared.Math.Vec2(
                CatmullRomHalf(geom.Positions[prev].X, geom.Positions[i].X, geom.Positions[next].X, geom.Positions[next2].X),
                CatmullRomHalf(geom.Positions[prev].Y, geom.Positions[i].Y, geom.Positions[next].Y, geom.Positions[next2].Y));

            var midTan = geom.Positions[next] - geom.Positions[i];
            var midHeading = midTan.Length > 1e-6 ? Math.Atan2(midTan.Y, midTan.X) : geom.Headings[i];

            samples.Add(new TrajectorySample(
                SMeters: midS,
                LateralOffsetMeters: midAlphaClamped,
                PositionMeters: midPos,
                HeadingRadians: midHeading,
                CurvatureInvMeters: 0.5 * (geom.Curvatures[i] + geom.Curvatures[next]),
                TargetSpeedMps: 0.5 * (profile.SpeedMps[i] + profile.SpeedMps[next]),
                TargetAxMps2: 0.5 * (profile.AxMps2[i] + profile.AxMps2[next]),
                TargetAyMps2: 0.5 * (profile.AyMps2[i] + profile.AyMps2[next]),
                ThrottleDemand: 0.5 * (profile.ThrottleDemand[i] + profile.ThrottleDemand[next]),
                BrakeDemand: 0.5 * (profile.BrakeDemand[i] + profile.BrakeDemand[next]),
                FrictionUtilization: 0.5 * (profile.FrictionUtilization[i] + profile.FrictionUtilization[next])));
        }

        return new PlannedTrajectory
        {
            GeometryHash = track.GeometryHash,
            VehicleProfileId = vehicle.Id,
            Objective = objective,
            Strategy = strategy,
            SolverVersion = CurrentSolverVersion,
            PredictedLapTimeSeconds = profile.LapTimeSeconds,
            SectorTimesSeconds = profile.SectorTimesSeconds,
            TopSpeedMps = profile.TopSpeedMps,
            MinCornerSpeedMps = profile.MinCornerSpeedMps,
            PeakLateralG = profile.PeakLateralG,
            PeakBrakingG = profile.PeakBrakingG,
            PeakAccelG = profile.PeakAccelG,
            PeakCurvatureInvMeters = profile.PeakCurvatureInvMeters,
            IsFallback = isFallback,
            Samples = samples,
            BrakingMarkers = brakingMarkers,
            ApexMarkers = apexMarkers,
            Diagnostics = diagnostics
        };
    }

    private static double CatmullRomHalf(double p0, double p1, double p2, double p3) =>
        (-p0 + 9.0 * p1 + 9.0 * p2 - p3) * 0.0625;
}
