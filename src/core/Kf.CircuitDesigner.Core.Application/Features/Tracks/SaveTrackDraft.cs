using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class SaveTrackDraft
{
    public sealed record Command(TrackDraft Draft) : IRequest<Result<int>>;

    public sealed class Handler(ITrackProjectStore store) : IRequestHandler<Command, Result<int>>
    {
        public async Task<Result<int>> Handle(Command request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.Draft.Name))
            {
                return Result<int>.Failure("name-required", "Circuit name cannot be empty.");
            }

            request.Draft.Revision++;
            await store.SaveAsync(request.Draft, cancellationToken);
            return Result<int>.Success(request.Draft.Revision);
        }
    }
}
