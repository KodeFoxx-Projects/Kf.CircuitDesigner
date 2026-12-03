using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.RacingLines;

/// <summary>
/// Computes Centreline, Minimum-Curvature QP, and Time-Optimal racing lines for a compiled track,
/// vehicle class, and driver strategy via MediatR CQRS.
/// </summary>
public sealed class ComputeRacingLine
{
    public sealed record Query(
        CompiledTrack Track,
        string VehicleProfileId,
        DriverStrategy Strategy = DriverStrategy.Balanced) : IRequest<Result<RacingLineComparison>>;

    public sealed class Handler(IRacingLineSolver solver)
        : IRequestHandler<Query, Result<RacingLineComparison>>
    {
        public Task<Result<RacingLineComparison>> Handle(Query request, CancellationToken cancellationToken)
        {
            var descriptor = VehicleProfileCatalog.All
                .FirstOrDefault(v => string.Equals(v.Profile.Id, request.VehicleProfileId, StringComparison.OrdinalIgnoreCase))
                ?? VehicleProfileCatalog.All[0];

            var result = solver.SolveComparison(request.Track, descriptor.Profile, request.Strategy);
            return Task.FromResult(result);
        }
    }
}
