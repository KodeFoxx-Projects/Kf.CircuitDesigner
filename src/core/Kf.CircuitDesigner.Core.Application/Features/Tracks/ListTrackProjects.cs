using Kf.CircuitDesigner.Core.Application.Abstractions;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class ListTrackProjects
{
    public sealed record Query : IRequest<IReadOnlyList<TrackProjectSummary>>;

    public sealed class Handler(ITrackProjectStore store) : IRequestHandler<Query, IReadOnlyList<TrackProjectSummary>>
    {
        public Task<IReadOnlyList<TrackProjectSummary>> Handle(Query request, CancellationToken cancellationToken) =>
            store.ListAsync(cancellationToken);
    }
}
