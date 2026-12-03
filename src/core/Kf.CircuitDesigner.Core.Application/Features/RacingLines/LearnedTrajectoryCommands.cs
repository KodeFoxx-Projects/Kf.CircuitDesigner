using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.RacingLines;

public static class ListLearnedTrajectories
{
    public sealed record Query(string GeometryHash, string? VehicleProfileId = null) : IRequest<IReadOnlyList<LearnedTrajectoryProfile>>;

    public sealed class Handler(ILearnedTrajectoryStore store) : IRequestHandler<Query, IReadOnlyList<LearnedTrajectoryProfile>>
    {
        public Task<IReadOnlyList<LearnedTrajectoryProfile>> Handle(Query request, CancellationToken cancellationToken) =>
            store.ListForGeometryAsync(request.GeometryHash, request.VehicleProfileId, cancellationToken);
    }
}

public static class SaveLearnedTrajectory
{
    public sealed record Command(LearnedTrajectoryProfile Profile) : IRequest<Result<LearnedTrajectoryProfile>>;

    public sealed class Handler(ILearnedTrajectoryStore store) : IRequestHandler<Command, Result<LearnedTrajectoryProfile>>
    {
        public async Task<Result<LearnedTrajectoryProfile>> Handle(Command request, CancellationToken cancellationToken)
        {
            await store.SaveAsync(request.Profile, cancellationToken);
            return Result<LearnedTrajectoryProfile>.Success(request.Profile);
        }
    }
}

public static class ClearLearnedTrajectory
{
    public sealed record Command(
        string GeometryHash,
        string VehicleProfileId,
        TrajectoryCircumstance? Circumstance = null) : IRequest<Result<bool>>;

    public sealed class Handler(ILearnedTrajectoryStore store) : IRequestHandler<Command, Result<bool>>
    {
        public async Task<Result<bool>> Handle(Command request, CancellationToken cancellationToken)
        {
            await store.ClearForTrackVehicleAsync(request.GeometryHash, request.VehicleProfileId, request.Circumstance, cancellationToken);
            return Result<bool>.Success(true);
        }
    }
}
