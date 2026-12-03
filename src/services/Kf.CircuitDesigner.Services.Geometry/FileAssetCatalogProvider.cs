using System.Text.Json;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Shared.Assets;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Loads the extensible pack-based assets/catalog.json from app bundle wwwroot/assets or repo assets folder.
/// </summary>
public sealed class FileAssetCatalogProvider(string? explicitCatalogPath = null) : IAssetCatalogProvider
{
    private AssetCatalogDocument? _cached;

    public async Task<AssetCatalogDocument> LoadCatalogAsync(CancellationToken cancellationToken = default)
    {
        if (_cached is not null) return _cached;

        var path = explicitCatalogPath ?? ResolveCatalogPath();
        if (path is null || !File.Exists(path))
        {
            return new AssetCatalogDocument();
        }

        await using var stream = File.OpenRead(path);
        var doc = await JsonSerializer.DeserializeAsync<AssetCatalogDocument>(stream, cancellationToken: cancellationToken);
        _cached = doc ?? new AssetCatalogDocument();
        return _cached;
    }

    private static string? ResolveCatalogPath()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "wwwroot", "assets", "catalog.json"),
            Path.Combine(baseDir, "assets", "catalog.json")
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }

        // Fallback walk upward for test runners / dev launches.
        var dir = new DirectoryInfo(baseDir);
        while (dir is not null)
        {
            var repoCatalog = Path.Combine(dir.FullName, "assets", "catalog.json");
            if (File.Exists(repoCatalog)) return repoCatalog;
            dir = dir.Parent;
        }

        return null;
    }
}
