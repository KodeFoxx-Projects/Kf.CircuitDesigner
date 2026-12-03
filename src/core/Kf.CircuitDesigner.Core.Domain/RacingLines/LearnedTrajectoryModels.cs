using Kf.CircuitDesigner.Core.Domain.Tracks;

namespace Kf.CircuitDesigner.Core.Domain.RacingLines;

/// <summary>
/// Track weather / surface moisture condition affecting real tyre grip and kerb slickness.
/// Strictly scales physical friction <= 1.0 (never inflates grip above dry peak mu).
/// </summary>
public enum TrackSurfaceCondition
{
    Dry = 0,
    Damp = 1,
    Wet = 2
}

/// <summary>
/// Physical circumstance bucket for Level 3 circumstance-aware learned trajectories.
/// Prevents mixing incomparable regimes (e.g. Dry Quali fresh tyres vs Wet track vs Worn stint vs Traffic).
/// </summary>
public enum TrajectoryCircumstance
{
    DryQualifying = 0,
    DryWornTyres = 1,
    WetTrack = 2,
    RaceTrafficAlternate = 3
}

/// <summary>
/// Level 1 empirical breakdown explaining HOW a faster real 120 Hz car raced a corner window
/// (from corner entry through the entire following straight to the next braking point).
/// </summary>
public sealed record LearnedCornerInsight(
    int CornerNumber,
    string CornerName,
    double EntrySMeters,
    double ApexSMeters,
    double ExitSMeters,
    double BaselineSegmentTimeSeconds,
    double BestSegmentTimeSeconds,
    double TimeDeltaSeconds,
    double BaselineApexOffsetMeters,
    double ApexLateralOffsetMeters,
    double BrakePointShiftMeters,
    double EntrySpeedMps,
    double ApexSpeedMps,
    double ExitSpeedMps,
    double PeakSlipDegrees,
    string Summary,
    string LearnedFromDriver,
    DateTimeOffset LearnedAtUtc);

/// <summary>
/// Level 3 empirically validated off-line passing arc learned from clean wheel-to-wheel overtakes in Race Mode.
/// </summary>
public sealed record LearnedPassingArc(
    int CornerNumber,
    string CornerName,
    double StartSMeters,
    double EndSMeters,
    TrackSide PreferredSide,
    double AverageLateralOffsetMeters,
    double AchievedSpeedMps,
    int CleanPassCount,
    DateTimeOffset LastValidatedUtc);

/// <summary>
/// Persistent empirical &amp; closed-loop learned trajectory profile stored in SQLite,
/// strictly keyed by (GeometryHash, VehicleProfileId, Circumstance).
/// </summary>
public sealed record LearnedTrajectoryProfile(
    string Id,
    string GeometryHash,
    string VehicleProfileId,
    TrajectoryCircumstance Circumstance,
    double BaselineLapSeconds,
    double BestRealizedLapSeconds,
    double CompositeBestLapSeconds,
    int CleanLapsAnalyzed,
    int AcceptedCornerUpdates,
    int RejectedLapsCount,
    string LastLearnedDriver,
    DateTimeOffset UpdatedAtUtc,
    PlannedTrajectory LearnedTrajectory,
    IReadOnlyList<TrajectorySample> BestRealizedLapSamples,
    IReadOnlyList<LearnedCornerInsight> CornerInsights,
    IReadOnlyList<LearnedPassingArc> PassingArcs)
{
    public static string BuildKey(string geometryHash, string vehicleProfileId, TrajectoryCircumstance circumstance) =>
        $"{geometryHash}:{vehicleProfileId}:{circumstance}";
}

/// <summary>
/// Live diagnostic summary surfaced in SimulationSessionSnapshot so the user sees
/// exactly when and why a trajectory learned from a lap or rejected it.
/// </summary>
public sealed record TrajectoryLearningFeedback(
    bool AutoLearnEnabled,
    TrackSurfaceCondition SurfaceCondition,
    TrajectoryCircumstance ActiveCircumstance,
    int CleanLapsAnalyzed,
    int AcceptedCornerUpdates,
    int RejectedLapsCount,
    double? BestRealizedLapSeconds,
    double? CompositeBestLapSeconds,
    string LastStatusMessage,
    IReadOnlyList<LearnedCornerInsight> TopCornerInsights,
    int ValidatedPassingArcCount);
