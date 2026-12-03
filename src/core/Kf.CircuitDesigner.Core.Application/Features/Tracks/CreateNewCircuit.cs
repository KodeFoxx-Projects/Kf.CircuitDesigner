using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using Kf.CircuitDesigner.Core.Shared.Math;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class CreateNewCircuit
{
    public sealed record Command(string Name) : IRequest<Result<OpenCircuit.OpenedCircuitViewModel>>;

    public sealed class Handler(ITrackCompiler compiler)
        : IRequestHandler<Command, Result<OpenCircuit.OpenedCircuitViewModel>>
    {
        public Task<Result<OpenCircuit.OpenedCircuitViewModel>> Handle(Command request, CancellationToken cancellationToken)
        {
            var draft = StarterCircuitFactory.CreateBlankLoop(
                string.IsNullOrWhiteSpace(request.Name) ? "Untitled Circuit" : request.Name.Trim());
            var compiled = compiler.Compile(draft);
            if (compiled.IsFailure)
                return Task.FromResult(Result<OpenCircuit.OpenedCircuitViewModel>.Failure(compiled.ErrorCode!, compiled.ErrorMessage!));

            return Task.FromResult(Result<OpenCircuit.OpenedCircuitViewModel>.Success(
                new OpenCircuit.OpenedCircuitViewModel(draft, compiled.Value!, IsSavedInDatabase: false)));
        }
    }
}
