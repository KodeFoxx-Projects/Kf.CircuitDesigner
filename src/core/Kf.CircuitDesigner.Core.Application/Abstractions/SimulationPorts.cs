using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;

namespace Kf.CircuitDesigner.Core.Application.Abstractions;

/// <summary>
/// Stateful 120 Hz fixed-step simulation engine port powering both Hotlap Lab (single car + ghost + telemetry)
/// and dedicated Multi-Car Race Mode (2–8 cars + tactical passing AI + OBB contact + timing tower).
/// </summary>
public interface ISimulationSessionService
{
    void StartHotlap(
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
        IReadOnlyList<LearnedTrajectoryProfile>? learnedProfiles = null);

    void UpdateHotlapLiveMode(
        HotlapProgramMode programMode,
        DriverStrategy strategy,
        PlannedTrajectory trajectory,
        int targetLaps,
        DriverProfile? driver = null,
        TrackSurfaceCondition? surfaceCondition = null,
        bool? autoLearn = null);

    void StartRace(
        CompiledTrack track,
        RaceConfiguration configuration,
        IReadOnlyDictionary<string, VehicleProfile> profilesById,
        IReadOnlyDictionary<string, PlannedTrajectory> trajectoriesByCarId,
        TrackSurfaceCondition surfaceCondition = TrackSurfaceCondition.Dry,
        bool autoLearn = true,
        IReadOnlyList<LearnedTrajectoryProfile>? learnedProfiles = null);

    void Play();
    void Pause();
    void SetPlaybackRate(double rate);
    void SetFollowedCar(string? carId);
    void StepSingleTick();
    SimulationSessionSnapshot AdvanceWallClock(double wallDeltaSeconds);
    SimulationSessionSnapshot GetSnapshot();
    IReadOnlyList<LearnedTrajectoryProfile> ConsumeUpdatedLearnedProfiles();
}

public interface ISessionLogStore
{
    Task SaveAsync(SessionLogRecord record, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SessionLogRecord>> ListAsync(Guid? trackDraftId = null, int limit = 25, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public interface IDriverProfileStore
{
    Task<IReadOnlyList<DriverProfile>> ListCustomAsync(CancellationToken cancellationToken = default);
    Task SaveCustomAsync(DriverProfile profile, CancellationToken cancellationToken = default);
    Task DeleteCustomAsync(string id, CancellationToken cancellationToken = default);
}
