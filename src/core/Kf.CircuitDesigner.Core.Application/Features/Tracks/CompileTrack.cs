using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class CompileTrack
{
    public sealed record Command(TrackDraft Draft) : IRequest<Result<CompiledTrack>>;

    public sealed class Handler(ITrackCompiler compiler) : IRequestHandler<Command, Result<CompiledTrack>>
    {
        public Task<Result<CompiledTrack>> Handle(Command request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(compiler.Compile(request.Draft));
        }
    }
}
