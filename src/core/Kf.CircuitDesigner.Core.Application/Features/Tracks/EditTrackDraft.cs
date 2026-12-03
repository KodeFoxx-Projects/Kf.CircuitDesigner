using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using Kf.CircuitDesigner.Core.Shared.Math;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

/// <summary>
/// CQRS command family that executes domain mutations on TrackDraft and immediately recompiles via ITrackCompiler.
/// Keeps all editing invariants and compilation strictly inside Domain + Application + Geometry.
/// </summary>
public sealed class EditTrackDraft
{
    public sealed record EditResult(TrackDraft Draft, CompiledTrack Compiled, Guid? AffectedNodeId);

    public sealed record MoveNodeCommand(TrackDraft Draft, Guid NodeId, Vec2 PositionMeters)
        : IRequest<Result<EditResult>>;

    public sealed record UpdateNodeHandlesCommand(
        TrackDraft Draft,
        Guid NodeId,
        Vec2 HandleInMeters,
        Vec2 HandleOutMeters,
        bool Symmetric) : IRequest<Result<EditResult>>;

    public sealed record ResetNodeHandlesCommand(TrackDraft Draft, Guid NodeId)
        : IRequest<Result<EditResult>>;

    public sealed record SetNodeGeometryCommand(
        TrackDraft Draft,
        Guid NodeId,
        double? RoadWidthMeters,
        double CrossfallDegrees) : IRequest<Result<EditResult>>;

    public sealed record InsertNodeCommand(TrackDraft Draft, int AfterIndex, Vec2 PositionMeters)
        : IRequest<Result<EditResult>>;

    public sealed record RemoveNodeCommand(TrackDraft Draft, Guid NodeId)
        : IRequest<Result<EditResult>>;

    public sealed record UpdateSettingsCommand(
        TrackDraft Draft,
        string Name,
        double DefaultRoadWidthMeters,
        TravelDirection DrivingDirection,
        BankingMode BankingMode) : IRequest<Result<EditResult>>;

    public sealed class Handler(ITrackCompiler compiler) :
        IRequestHandler<MoveNodeCommand, Result<EditResult>>,
        IRequestHandler<UpdateNodeHandlesCommand, Result<EditResult>>,
        IRequestHandler<ResetNodeHandlesCommand, Result<EditResult>>,
        IRequestHandler<SetNodeGeometryCommand, Result<EditResult>>,
        IRequestHandler<InsertNodeCommand, Result<EditResult>>,
        IRequestHandler<RemoveNodeCommand, Result<EditResult>>,
        IRequestHandler<UpdateSettingsCommand, Result<EditResult>>
    {
        public Task<Result<EditResult>> Handle(MoveNodeCommand request, CancellationToken ct) =>
            ApplyAndCompile(request.Draft, d => d.MoveNode(request.NodeId, request.PositionMeters), request.NodeId);

        public Task<Result<EditResult>> Handle(UpdateNodeHandlesCommand request, CancellationToken ct) =>
            ApplyAndCompile(
                request.Draft,
                d => d.UpdateNodeHandles(request.NodeId, request.HandleInMeters, request.HandleOutMeters, request.Symmetric),
                request.NodeId);

        public Task<Result<EditResult>> Handle(ResetNodeHandlesCommand request, CancellationToken ct) =>
            ApplyAndCompile(request.Draft, d => d.ResetNodeHandles(request.NodeId), request.NodeId);

        public Task<Result<EditResult>> Handle(SetNodeGeometryCommand request, CancellationToken ct) =>
            ApplyAndCompile(
                request.Draft,
                d => d.SetNodeGeometry(request.NodeId, request.RoadWidthMeters, request.CrossfallDegrees),
                request.NodeId);

        public Task<Result<EditResult>> Handle(InsertNodeCommand request, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(request.Draft);
            var mutated = next.InsertNodeAfter(request.AfterIndex, request.PositionMeters);
            if (mutated.IsFailure)
                return Task.FromResult(Result<EditResult>.Failure(mutated.ErrorCode!, mutated.ErrorMessage!));

            return CompileNext(next, mutated.Value!.Id);
        }

        public Task<Result<EditResult>> Handle(RemoveNodeCommand request, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(request.Draft);
            var mutated = next.RemoveNode(request.NodeId);
            if (mutated.IsFailure)
                return Task.FromResult(Result<EditResult>.Failure(mutated.ErrorCode!, mutated.ErrorMessage!));

            return CompileNext(next, affectedNodeId: null);
        }

        public Task<Result<EditResult>> Handle(UpdateSettingsCommand request, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(request.Draft);
            next.UpdateSettings(request.Name, request.DefaultRoadWidthMeters, request.DrivingDirection, request.BankingMode);
            return CompileNext(next, affectedNodeId: null);
        }

        private Task<Result<EditResult>> ApplyAndCompile<T>(
            TrackDraft original,
            Func<TrackDraft, Result<T>> mutate,
            Guid? affectedNodeId)
        {
            var next = TrackDraftHistory.DeepClone(original);
            var result = mutate(next);
            if (result.IsFailure)
                return Task.FromResult(Result<EditResult>.Failure(result.ErrorCode!, result.ErrorMessage!));

            return CompileNext(next, affectedNodeId);
        }

        private Task<Result<EditResult>> CompileNext(TrackDraft next, Guid? affectedNodeId)
        {
            var compiled = compiler.Compile(next);
            if (compiled.IsFailure)
                return Task.FromResult(Result<EditResult>.Failure(compiled.ErrorCode!, compiled.ErrorMessage!));

            return Task.FromResult(Result<EditResult>.Success(new EditResult(next, compiled.Value!, affectedNodeId)));
        }
    }
}
