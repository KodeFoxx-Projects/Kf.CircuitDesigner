using System.Text.Json;
using Kf.CircuitDesigner.Core.Shared.Assets;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class AssetCatalogTests
{
    [Fact]
    public void BundledAssetCatalog_ResolvesEveryDeclaredFileOnDisk()
    {
        var repoRoot = FindRepoRoot();
        var assetsDir = Path.Combine(repoRoot, "assets");
        var catalogPath = Path.Combine(assetsDir, "catalog.json");

        Assert.True(File.Exists(catalogPath), $"Expected catalog at {catalogPath}");

        var catalog = JsonSerializer.Deserialize<AssetCatalogDocument>(File.ReadAllText(catalogPath));
        Assert.NotNull(catalog);
        Assert.True(catalog.Packs.Count >= 2);
        Assert.True(catalog.Assets.Count >= 36);

        foreach (var pack in catalog.Packs)
        {
            var manifestPath = Path.Combine(assetsDir, pack.Manifest.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(manifestPath), $"Missing pack manifest: {manifestPath}");
        }

        foreach (var asset in catalog.Assets)
        {
            Assert.NotEmpty(asset.Paths);
            foreach (var (kind, relPath) in asset.Paths)
            {
                var fullPath = Path.Combine(assetsDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(fullPath), $"Missing {kind} file for asset {asset.Id}: {fullPath}");
            }
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Kf.CircuitDesigner.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate Kf.CircuitDesigner.slnx from test output directory.");
    }
}
