using Kf.CircuitDesigner.Core.Application.Abstractions;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class DeleteTrackProject
{
    public sealed record Command(Guid Id) : IRequest<Unit>;

    public sealed class Handler(ITrackProjectStore store) : IRequestHandler<Command, Unit>
    {
        public async Task<Unit> Handle(Command request, CancellationToken cancellationToken)
        {
            await store.DeleteAsync(request.Id, cancellationToken);
            return Unit.Value;
        }
    }
}
