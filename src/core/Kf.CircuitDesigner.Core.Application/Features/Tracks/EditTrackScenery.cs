using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using Kf.CircuitDesigner.Core.Shared.Math;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class EditTrackScenery
{
    public sealed record AddItemCommand(
        TrackDraft Draft,
        string AssetId,
        Vec2 PositionMeters,
        double RotationRadians,
        double Scale = 1.0) : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record UpdateItemCommand(
        TrackDraft Draft,
        Guid ItemId,
        Vec2 PositionMeters,
        double? RotationRadians = null,
        double? Scale = null) : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record RemoveItemCommand(TrackDraft Draft, Guid ItemId)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record ClearAllCommand(TrackDraft Draft)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed class Handler(ITrackCompiler compiler) :
        IRequestHandler<AddItemCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<UpdateItemCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<RemoveItemCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<ClearAllCommand, Result<EditTrackDraft.EditResult>>
    {
        public Task<Result<EditTrackDraft.EditResult>> Handle(AddItemCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            var added = next.AddSceneryItem(req.AssetId, req.PositionMeters, req.RotationRadians, req.Scale);
            return CompileResult(next, added.Id);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(UpdateItemCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            var updated = next.UpdateSceneryItem(req.ItemId, req.PositionMeters, req.RotationRadians, req.Scale);
            if (updated.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(updated.ErrorCode!, updated.ErrorMessage!));
            return CompileResult(next, req.ItemId);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(RemoveItemCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            if (!next.RemoveSceneryItem(req.ItemId))
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure("scenery-not-found", "Scenery item not found."));
            return CompileResult(next, null);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(ClearAllCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            next.Scenery.Clear();
            return CompileResult(next, null);
        }

        private Task<Result<EditTrackDraft.EditResult>> CompileResult(TrackDraft next, Guid? affectedId)
        {
            var compiled = compiler.Compile(next);
            if (compiled.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(compiled.ErrorCode!, compiled.ErrorMessage!));
            return Task.FromResult(Result<EditTrackDraft.EditResult>.Success(new EditTrackDraft.EditResult(next, compiled.Value!, affectedId)));
        }
    }
}
