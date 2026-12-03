using System.Text.Json.Serialization;

namespace Kf.CircuitDesigner.Core.Shared.Assets;

public sealed class AssetCatalogDocument
{
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; init; } = "1.0.0";

    [JsonPropertyName("product")]
    public string Product { get; init; } = "Kf.CircuitDesigner";

    [JsonPropertyName("packs")]
    public List<AssetPackRegistration> Packs { get; init; } = [];

    [JsonPropertyName("assets")]
    public List<AssetDescriptor> Assets { get; init; } = [];
}

public sealed class AssetPackRegistration
{
    [JsonPropertyName("packId")]
    public required string PackId { get; init; }

    [JsonPropertyName("manifest")]
    public required string Manifest { get; init; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;
}

public sealed class AssetDescriptor
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("packId")]
    public required string PackId { get; init; }

    [JsonPropertyName("category")]
    public required string Category { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("paths")]
    public Dictionary<string, string> Paths { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("sha256")]
    public Dictionary<string, string?> Sha256 { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("sizeMeters")]
    public AssetSizeMeters SizeMeters { get; init; } = new();

    [JsonPropertyName("pivot")]
    public AssetPivot Pivot { get; init; } = new();

    [JsonPropertyName("recolourableBodyMask")]
    public bool RecolourableBodyMask { get; init; }

    [JsonPropertyName("licenseId")]
    public string LicenseId { get; init; } = "project-original";

    [JsonPropertyName("tags")]
    public List<string> Tags { get; init; } = [];
}

public sealed class AssetSizeMeters
{
    [JsonPropertyName("width")]
    public double Width { get; init; }

    [JsonPropertyName("height")]
    public double Height { get; init; }
}

public sealed class AssetPivot
{
    [JsonPropertyName("x")]
    public double X { get; init; } = 0.5;

    [JsonPropertyName("y")]
    public double Y { get; init; } = 0.5;
}
