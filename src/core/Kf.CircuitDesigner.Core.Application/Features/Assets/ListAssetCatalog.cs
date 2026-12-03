using Kf.CircuitDesigner.Core.Application.Abstractions;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Assets;

public sealed class ListAssetCatalog
{
    public sealed record Query : IRequest<IReadOnlyList<SceneryAssetViewModel>>;

    public sealed record SceneryAssetViewModel(
        string Id,
        string PackId,
        string Category,
        string Name,
        string PngRelativeUrl,
        double WidthMeters,
        double HeightMeters);

    public sealed class Handler(IAssetCatalogProvider provider)
        : IRequestHandler<Query, IReadOnlyList<SceneryAssetViewModel>>
    {
        private static readonly HashSet<string> PlaceableCategories = new(StringComparer.OrdinalIgnoreCase)
        {
            "building", "barrier", "foliage", "track-furniture", "furniture"
        };

        public async Task<IReadOnlyList<SceneryAssetViewModel>> Handle(Query request, CancellationToken cancellationToken)
        {
            var doc = await provider.LoadCatalogAsync(cancellationToken);
            var list = new List<SceneryAssetViewModel>();

            foreach (var asset in doc.Assets)
            {
                if (!PlaceableCategories.Contains(asset.Category)) continue;
                if (!asset.Paths.TryGetValue("png", out var pngPath) || string.IsNullOrWhiteSpace(pngPath)) continue;

                var normalizedUrl = pngPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)
                    ? pngPath
                    : $"assets/{pngPath.TrimStart('/')}";

                list.Add(new SceneryAssetViewModel(
                    asset.Id,
                    asset.PackId,
                    asset.Category,
                    asset.Name,
                    normalizedUrl,
                    asset.SizeMeters.Width,
                    asset.SizeMeters.Height));
            }

            return list;
        }
    }
}
