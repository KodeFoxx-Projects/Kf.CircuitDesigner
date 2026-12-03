using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class OpenCircuit
{
    public sealed record Query(Guid Id) : IRequest<Result<OpenedCircuitViewModel>>;

    public sealed record OpenedCircuitViewModel(TrackDraft Draft, CompiledTrack Compiled, bool IsSavedInDatabase);

    public sealed class Handler(ITrackProjectStore store, ITrackCompiler compiler)
        : IRequestHandler<Query, Result<OpenedCircuitViewModel>>
    {
        public async Task<Result<OpenedCircuitViewModel>> Handle(Query request, CancellationToken cancellationToken)
        {
            var fromDb = await store.GetByIdAsync(request.Id, cancellationToken);
            var isSaved = fromDb is not null;
            var draft = fromDb ?? StarterCircuitFactory.CreateAll().FirstOrDefault(s => s.Id == request.Id);

            if (draft is null)
            {
                return Result<OpenedCircuitViewModel>.Failure("circuit-not-found", "Requested circuit was not found.");
            }

            var compiled = compiler.Compile(draft);
            if (compiled.IsFailure)
            {
                return Result<OpenedCircuitViewModel>.Failure(compiled.ErrorCode!, compiled.ErrorMessage!);
            }

            return Result<OpenedCircuitViewModel>.Success(new OpenedCircuitViewModel(draft, compiled.Value!, isSaved));
        }
    }
}
