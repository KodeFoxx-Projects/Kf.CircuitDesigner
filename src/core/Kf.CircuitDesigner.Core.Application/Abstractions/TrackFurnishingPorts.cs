using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Assets;

namespace Kf.CircuitDesigner.Core.Application.Abstractions;

public interface ITrackFurnishingGenerator
{
    IReadOnlyList<SurfaceStripDraft> SuggestApexKerbs(TrackDraft draft, CompiledTrack compiled);
    PitLaneDraft GenerateStarterPitLane(TrackDraft draft, CompiledTrack compiled, TrackSide side, double widthMeters, double speedLimitMps);
}

public interface IAssetCatalogProvider
{
    Task<AssetCatalogDocument> LoadCatalogAsync(CancellationToken cancellationToken = default);
}
