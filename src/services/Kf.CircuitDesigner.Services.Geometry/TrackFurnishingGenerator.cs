using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;

namespace Kf.CircuitDesigner.Services.Geometry;

public sealed class TrackFurnishingGenerator : ITrackFurnishingGenerator
{
    public IReadOnlyList<SurfaceStripDraft> SuggestApexKerbs(TrackDraft draft, CompiledTrack compiled) =>
        KerbSuggestionGenerator.SuggestForDraft(draft, compiled);

    public PitLaneDraft GenerateStarterPitLane(
        TrackDraft draft,
        CompiledTrack compiled,
        TrackSide side,
        double widthMeters,
        double speedLimitMps)
    {
        var isReversed = draft.DrivingDirection != draft.AuthoringDirection;
        return PitLaneCompiler.GenerateStarterPitLane(
            compiled.Samples,
            compiled.LengthMeters,
            side,
            isReversed,
            widthMeters,
            speedLimitMps);
    }
}
