using Kf.CircuitDesigner.Core.Domain.Tracks;

namespace Kf.CircuitDesigner.Core.Domain.Simulation;

/// <summary>
/// Pure driver actuator interface shared identically by AI and human drivers.
/// </summary>
public readonly record struct CarActuatorInputs(
    double SteerRadians,
    double Throttle,
    double Brake);

public readonly record struct WheelSurfaceSample(
    SurfaceMaterial Material,
    double GripFactor,
    double RollingResistanceCoeff);

public enum TacticalState
{
    Follow = 0,
    PassLeft = 1,
    PassRight = 2,
    SideBySide = 3,
    Defend = 4,
    Abort = 5,
    Rejoin = 6
}

/// <summary>
/// Hotlap Lab single-car session programs (distinct from multi-car Race Mode).
/// Strictly use honest physical grip (<= 1.0) while shaping stint length and pace discipline.
/// </summary>
public enum HotlapProgramMode
{
    Reconnaissance = 0,
    LongRun = 1,
    QualifyingPush = 2
}

/// <summary>
/// Factual braking zone measured directly from recorded 120 Hz telemetry samples.
/// </summary>
public sealed record RecordedBrakingZone(
    string CornerTag,
    double StartSMeters,
    double EntrySpeedMps,
    double ApexSpeedMps,
    double ExitSpeedMps,
    double PeakBrakingG,
    double BrakingDistanceMeters,
    double TrailBrakeSeconds);

/// <summary>
/// Persistent per-session telemetry &amp; braking log record stored in SQLite.
/// </summary>
public sealed record SessionLogRecord(
    Guid Id,
    Guid TrackDraftId,
    string TrackName,
    string GeometryHash,
    string VehicleProfileId,
    string VehicleName,
    HotlapProgramMode ProgramMode,
    DriverStrategy Strategy,
    DateTimeOffset StartedAtUtc,
    double BestLapSeconds,
    double AverageLapSeconds,
    double PeakSpeedMps,
    double PeakLateralG,
    double PeakBrakingG,
    IReadOnlyList<RecordedLapSummary> Laps,
    IReadOnlyList<RecordedBrakingZone> BrakingZones,
    string DriverName = "Predictable (Benchmark)",
    double DriverVariability = 0.0);

public sealed record RecordedLapSummary(
    int LapNumber,
    double LapTimeSeconds,
    IReadOnlyList<double> SectorTimesSeconds,
    double PeakSpeedMps,
    double PeakLateralG,
    double PeakBrakingG);

public sealed record RaceCarEntry(
    string CarId,
    string Code,
    string DisplayName,
    string VehicleProfileId,
    string PrimaryHex,
    string SecondaryHex,
    DriverStrategy Strategy,
    double PaceFactor = 1.0,
    int GridSlot = 1,
    DriverProfile? Driver = null);

public sealed record RaceConfiguration(
    int TargetLaps,
    bool RollingStart,
    IReadOnlyList<RaceCarEntry> Cars);

/// <summary>
/// Factual recorded telemetry point in SI units (convert to km/h or g only in UI adapters).
/// </summary>
public readonly record struct TelemetryPoint(
    double SMeters,
    double LapTimeSec,
    double SpeedMps,
    double Throttle,
    double Brake,
    double AxMps2,
    double AyMps2,
    double TyreUtilization,
    double LateralOffsetMeters,
    int Gear,
    double EngineRpm,
    double X,
    double Y,
    double HeadingRadians,
    double SteerRadians = 0.0,
    double SlipAngleRad = 0.0,
    SurfaceMaterial Surface = SurfaceMaterial.Asphalt);

public sealed record RecordedLap(
    int LapNumber,
    double LapTimeSeconds,
    IReadOnlyList<double> SectorTimesSeconds,
    double PeakSpeedMps,
    double PeakLateralG,
    double PeakBrakingG,
    IReadOnlyList<TelemetryPoint> Samples,
    IReadOnlyList<RecordedBrakingZone>? BrakingZones = null,
    bool IsCleanLap = true,
    bool HadOffTrack = false,
    bool HadCollision = false,
    bool HadTraffic = false,
    double AverageTyreCondition = 1.0,
    RacingLines.TrackSurfaceCondition SurfaceCondition = RacingLines.TrackSurfaceCondition.Dry,
    string DriverName = "Predictable",
    string? RejectionReason = null);

public sealed record RaceIncidentEvent(
    double SimTimeSeconds,
    string CarCode,
    string Message,
    string Severity);

public sealed record CarFrameSnapshot(
    string CarId,
    string Code,
    string DisplayName,
    string VehicleProfileId,
    string PrimaryHex,
    string SecondaryHex,
    double X,
    double Y,
    double HeadingRadians,
    double SteerRadians,
    double SpeedMps,
    double Throttle,
    double Brake,
    int Gear,
    double EngineRpm,
    double LatG,
    double LongG,
    double TyreUtilization,
    double TrackSMeters,
    double LateralOffsetMeters,
    double BodyWidthMeters,
    double BodyLengthMeters,
    SurfaceMaterial Surface,
    TacticalState TacticalState,
    int Position,
    int CompletedLaps,
    double TotalDistanceMeters,
    double GapToLeaderSeconds,
    double CurrentLapTimeSeconds,
    double? LastLapTimeSeconds,
    double? BestLapTimeSeconds,
    IReadOnlyList<double?> CurrentSectorTimes,
    IReadOnlyList<double?> BestSectorTimes,
    bool IsSlipping,
    bool Finished,
    DriverStrategy ActiveStrategy = DriverStrategy.Balanced,
    string DriverPhase = "READY",
    string DriverDecision = "",
    double TyreCondition = 1.0,
    string DriverName = "Predictable",
    string DriverArchetype = "EXACT BENCHMARK");

public sealed record GhostPoseSnapshot(
    double X,
    double Y,
    double HeadingRadians,
    double DeltaSeconds,
    double BodyWidthMeters,
    double BodyLengthMeters);

public sealed record SimulationSessionSnapshot(
    bool IsRaceMode,
    HotlapProgramMode ProgramMode,
    bool IsRunning,
    double SimTimeSeconds,
    double PlaybackRate,
    int TargetLaps,
    string? FollowedCarId,
    IReadOnlyList<CarFrameSnapshot> Cars,
    GhostPoseSnapshot? Ghost,
    IReadOnlyList<TelemetryPoint> ActiveLapTelemetry,
    RecordedLap? BestLap,
    IReadOnlyList<RecordedLap> CompletedLaps,
    IReadOnlyList<RecordedBrakingZone> LatestBrakingZones,
    IReadOnlyList<double?> OverallBestSectorTimes,
    IReadOnlyList<RaceIncidentEvent> Events,
    RacingLines.TrajectoryLearningFeedback? LearningFeedback = null);
