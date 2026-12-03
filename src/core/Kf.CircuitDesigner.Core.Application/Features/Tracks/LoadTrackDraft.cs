using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class LoadTrackDraft
{
    public sealed record Query(Guid Id) : IRequest<TrackDraft?>;

    public sealed class Handler(ITrackProjectStore store) : IRequestHandler<Query, TrackDraft?>
    {
        public Task<TrackDraft?> Handle(Query request, CancellationToken cancellationToken) =>
            store.GetByIdAsync(request.Id, cancellationToken);
    }
}
