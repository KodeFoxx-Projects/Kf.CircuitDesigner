using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using Kf.CircuitDesigner.Core.Shared.Math;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class EditTrackPitLane
{
    public sealed record GenerateCommand(
        TrackDraft Draft,
        TrackSide Side,
        double WidthMeters = 9.0,
        double SpeedLimitMps = 22.22) : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record MoveNodeCommand(TrackDraft Draft, int NodeIndex, Vec2 PositionMeters)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record UpdateSettingsCommand(TrackDraft Draft, double WidthMeters, double SpeedLimitMps)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record RemoveCommand(TrackDraft Draft)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed class Handler(ITrackCompiler compiler, ITrackFurnishingGenerator generator) :
        IRequestHandler<GenerateCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<MoveNodeCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<UpdateSettingsCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<RemoveCommand, Result<EditTrackDraft.EditResult>>
    {
        public Task<Result<EditTrackDraft.EditResult>> Handle(GenerateCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            var baseCompiled = compiler.Compile(next);
            if (baseCompiled.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(baseCompiled.ErrorCode!, baseCompiled.ErrorMessage!));

            var pit = generator.GenerateStarterPitLane(next, baseCompiled.Value!, req.Side, req.WidthMeters, req.SpeedLimitMps);
            next.SetPitLane(pit);
            return CompileResult(next);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(MoveNodeCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            if (next.PitLane is null && next.AutoPitLane)
            {
                var baseCompiled = compiler.Compile(next);
                if (baseCompiled.IsSuccess && baseCompiled.Value!.PitLane is { } autoPit)
                {
                    next.SetPitLane(new PitLaneDraft
                    {
                        Side = autoPit.Side,
                        WidthMeters = autoPit.WidthMeters,
                        SpeedLimitMps = autoPit.SpeedLimitMps,
                        ControlPointsMeters = autoPit.ControlPointsMeters.ToList()
                    });
                }
            }

            var moved = next.MovePitLaneNode(req.NodeIndex, req.PositionMeters);
            if (moved.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(moved.ErrorCode!, moved.ErrorMessage!));
            return CompileResult(next);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(UpdateSettingsCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            if (next.PitLane is null && next.AutoPitLane)
            {
                var baseCompiled = compiler.Compile(next);
                if (baseCompiled.IsSuccess && baseCompiled.Value!.PitLane is { } autoPit)
                {
                    next.SetPitLane(new PitLaneDraft
                    {
                        Side = autoPit.Side,
                        WidthMeters = autoPit.WidthMeters,
                        SpeedLimitMps = autoPit.SpeedLimitMps,
                        ControlPointsMeters = autoPit.ControlPointsMeters.ToList()
                    });
                }
            }

            var updated = next.UpdatePitLaneSettings(req.WidthMeters, req.SpeedLimitMps);
            if (updated.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(updated.ErrorCode!, updated.ErrorMessage!));
            return CompileResult(next);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(RemoveCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            next.AutoPitLane = false;
            next.SetPitLane(null);
            return CompileResult(next);
        }

        private Task<Result<EditTrackDraft.EditResult>> CompileResult(TrackDraft next)
        {
            var compiled = compiler.Compile(next);
            if (compiled.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(compiled.ErrorCode!, compiled.ErrorMessage!));
            return Task.FromResult(Result<EditTrackDraft.EditResult>.Success(new EditTrackDraft.EditResult(next, compiled.Value!, null)));
        }
    }
}
