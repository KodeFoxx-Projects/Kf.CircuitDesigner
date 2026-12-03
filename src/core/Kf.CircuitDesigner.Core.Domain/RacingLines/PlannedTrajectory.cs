using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Core.Domain.RacingLines;

public enum RacingLineObjective
{
    Centreline = 0,
    MinimumCurvature = 1,
    MinimumTime = 2,
    EmpiricalLearned = 3
}

/// <summary>
/// Immutable predicted trajectory produced by the periodic QP + friction-ellipse + minimum-time solver.
/// All quantities use SI units (m, s, rad, m/s, m/s²).
/// </summary>
public sealed class PlannedTrajectory
{
    public required string GeometryHash { get; init; }
    public required string VehicleProfileId { get; init; }
    public required RacingLineObjective Objective { get; init; }
    public required DriverStrategy Strategy { get; init; }
    public required string SolverVersion { get; init; }
    public required double PredictedLapTimeSeconds { get; init; }
    public required IReadOnlyList<double> SectorTimesSeconds { get; init; }
    public required double TopSpeedMps { get; init; }
    public required double MinCornerSpeedMps { get; init; }
    public required double PeakLateralG { get; init; }
    public required double PeakBrakingG { get; init; }
    public required double PeakAccelG { get; init; }
    public required double PeakCurvatureInvMeters { get; init; }
    public required bool IsFallback { get; init; }
    public required IReadOnlyList<TrajectorySample> Samples { get; init; }
    public required IReadOnlyList<BrakingMarker> BrakingMarkers { get; init; }
    public required IReadOnlyList<ApexMarker> ApexMarkers { get; init; }
    public required IReadOnlyList<string> Diagnostics { get; init; }
}

public readonly record struct TrajectorySample(
    double SMeters,
    double LateralOffsetMeters,
    Vec2 PositionMeters,
    double HeadingRadians,
    double CurvatureInvMeters,
    double TargetSpeedMps,
    double TargetAxMps2,
    double TargetAyMps2,
    double ThrottleDemand,
    double BrakeDemand,
    double FrictionUtilization);

public readonly record struct BrakingMarker(
    double SMeters,
    Vec2 PositionMeters,
    double EntrySpeedMps,
    double ApexSpeedMps,
    double BrakingDistanceMeters);

public readonly record struct ApexMarker(
    double SMeters,
    Vec2 PositionMeters,
    double SpeedMps,
    double LateralOffsetMeters,
    double CurvatureInvMeters,
    string CornerName);

/// <summary>
/// Full solver comparison bundle enabling side-by-side analysis of Centreline vs. Minimum-Curvature vs. Time-Optimal.
/// </summary>
public sealed record RacingLineComparison(
    PlannedTrajectory Centreline,
    PlannedTrajectory MinimumCurvature,
    PlannedTrajectory MinimumTime,
    double SolveDurationMs);
