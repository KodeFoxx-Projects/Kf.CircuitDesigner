using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared;

namespace Kf.CircuitDesigner.Core.Application.Abstractions;

public interface IRacingLineSolver
{
    Result<RacingLineComparison> SolveComparison(
        CompiledTrack track,
        VehicleProfile vehicle,
        DriverStrategy strategy = DriverStrategy.Balanced);

    Result<PlannedTrajectory> Solve(
        CompiledTrack track,
        VehicleProfile vehicle,
        RacingLineObjective objective = RacingLineObjective.MinimumTime,
        DriverStrategy strategy = DriverStrategy.Balanced);
}

public interface ILearnedTrajectoryStore
{
    Task<LearnedTrajectoryProfile?> GetAsync(
        string geometryHash,
        string vehicleProfileId,
        TrajectoryCircumstance circumstance,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LearnedTrajectoryProfile>> ListForGeometryAsync(
        string geometryHash,
        string? vehicleProfileId = null,
        CancellationToken cancellationToken = default);

    Task SaveAsync(LearnedTrajectoryProfile profile, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);

    Task ClearForTrackVehicleAsync(
        string geometryHash,
        string vehicleProfileId,
        TrajectoryCircumstance? circumstance = null,
        CancellationToken cancellationToken = default);
}
