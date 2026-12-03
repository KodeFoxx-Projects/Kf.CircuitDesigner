using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

public sealed class EditTrackFurnishings
{
    public sealed record AddSurfaceStripCommand(
        TrackDraft Draft,
        SurfaceMaterial Material,
        TrackSide ActiveSide,
        double ActiveStartFraction,
        double ActiveEndFraction,
        double WidthMeters,
        bool LockedByUser = true) : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record ToggleSurfaceStripLockCommand(TrackDraft Draft, Guid StripId)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record RemoveSurfaceStripCommand(TrackDraft Draft, Guid StripId)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record SuggestApexKerbsCommand(TrackDraft Draft)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record SetSectorsCommand(TrackDraft Draft, double S1Fraction, double S2Fraction)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record AddCornerLabelCommand(TrackDraft Draft, string Name, double ActiveFraction)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record RemoveCornerLabelCommand(TrackDraft Draft, Guid CornerId)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record AddSpeedTrapCommand(TrackDraft Draft, string Label, double ActiveFraction)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record SetAutoBuildCommand(
        TrackDraft Draft,
        bool AutoKerbs,
        bool AutoGravel,
        bool AutoPitLane,
        bool AutoScenery) : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed record RemoveSpeedTrapCommand(TrackDraft Draft, Guid TrapId)
        : IRequest<Result<EditTrackDraft.EditResult>>;

    public sealed class Handler(ITrackCompiler compiler, ITrackFurnishingGenerator generator) :
        IRequestHandler<AddSurfaceStripCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<ToggleSurfaceStripLockCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<RemoveSurfaceStripCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<SuggestApexKerbsCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<SetSectorsCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<AddCornerLabelCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<RemoveCornerLabelCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<AddSpeedTrapCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<RemoveSpeedTrapCommand, Result<EditTrackDraft.EditResult>>,
        IRequestHandler<SetAutoBuildCommand, Result<EditTrackDraft.EditResult>>
    {
        public Task<Result<EditTrackDraft.EditResult>> Handle(AddSurfaceStripCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            var isReversed = next.DrivingDirection != next.AuthoringDirection;
            var (authoredSide, authoredStart, authoredEnd) = ToAuthoredSpan(req.ActiveSide, req.ActiveStartFraction, req.ActiveEndFraction, isReversed);
            var strip = next.AddSurfaceStrip(req.Material, authoredSide, authoredStart, authoredEnd, req.WidthMeters, req.LockedByUser);
            return CompileResult(next, strip.Id);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(ToggleSurfaceStripLockCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            if (!next.ToggleSurfaceStripLock(req.StripId))
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure("strip-not-found", "Surface strip not found."));
            return CompileResult(next, req.StripId);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(RemoveSurfaceStripCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            if (!next.RemoveSurfaceStrip(req.StripId))
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure("strip-not-found", "Surface strip not found."));
            return CompileResult(next, null);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(SuggestApexKerbsCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            var baseCompiled = compiler.Compile(next);
            if (baseCompiled.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(baseCompiled.ErrorCode!, baseCompiled.ErrorMessage!));

            next.ClearUnlockedSurfaceStrips();
            var suggested = generator.SuggestApexKerbs(next, baseCompiled.Value!);
            next.SurfaceStrips.AddRange(suggested);
            return CompileResult(next, null);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(SetSectorsCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            next.SetSectorFractions(req.S1Fraction, req.S2Fraction);
            return CompileResult(next, null);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(AddCornerLabelCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            var isReversed = next.DrivingDirection != next.AuthoringDirection;
            var authoredFrac = isReversed ? Normalize(1.0 - req.ActiveFraction) : Normalize(req.ActiveFraction);
            var added = next.AddCornerLabel(req.Name, authoredFrac);
            return CompileResult(next, added.Id);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(RemoveCornerLabelCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            if (!next.RemoveCornerLabel(req.CornerId))
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure("corner-not-found", "Corner label not found."));
            return CompileResult(next, null);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(AddSpeedTrapCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            var isReversed = next.DrivingDirection != next.AuthoringDirection;
            var authoredFrac = isReversed ? Normalize(1.0 - req.ActiveFraction) : Normalize(req.ActiveFraction);
            var added = next.AddSpeedTrap(req.Label, authoredFrac);
            return CompileResult(next, added.Id);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(RemoveSpeedTrapCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            if (!next.RemoveSpeedTrap(req.TrapId))
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure("trap-not-found", "Speed trap not found."));
            return CompileResult(next, null);
        }

        public Task<Result<EditTrackDraft.EditResult>> Handle(SetAutoBuildCommand req, CancellationToken ct)
        {
            var next = TrackDraftHistory.DeepClone(req.Draft);
            next.AutoKerbs = req.AutoKerbs;
            next.AutoGravel = req.AutoGravel;
            next.AutoPitLane = req.AutoPitLane;
            next.AutoScenery = req.AutoScenery;
            return CompileResult(next, null);
        }

        private Task<Result<EditTrackDraft.EditResult>> CompileResult(TrackDraft next, Guid? affectedId)
        {
            var compiled = compiler.Compile(next);
            if (compiled.IsFailure)
                return Task.FromResult(Result<EditTrackDraft.EditResult>.Failure(compiled.ErrorCode!, compiled.ErrorMessage!));
            return Task.FromResult(Result<EditTrackDraft.EditResult>.Success(new EditTrackDraft.EditResult(next, compiled.Value!, affectedId)));
        }

        private static (TrackSide Side, double Start, double End) ToAuthoredSpan(
            TrackSide activeSide, double activeStart, double activeEnd, bool isReversed)
        {
            var a = Normalize(activeStart);
            var b = Normalize(activeEnd);
            if (!isReversed) return (activeSide, a, b);

            var side = activeSide switch
            {
                TrackSide.Left => TrackSide.Right,
                TrackSide.Right => TrackSide.Left,
                _ => TrackSide.Both
            };
            return (side, Normalize(1.0 - b), Normalize(1.0 - a));
        }

        private static double Normalize(double f)
        {
            var mod = f % 1.0;
            return mod < 0 ? mod + 1.0 : mod;
        }
    }
}
