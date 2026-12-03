using System.Text.RegularExpressions;
using Kf.CircuitDesigner.Core.Shared;

namespace Kf.CircuitDesigner.Core.Domain.Preferences;

/// <summary>
/// Curated F1-broadcast accent palettes. Only accent colors change; the dark obsidian/carbon base stays invariant.
/// </summary>
public sealed record ThemeAccentPreset(
    string Id,
    string Name,
    string AccentHex,
    string HoverHex);

public sealed record VehicleLiveryOverride(
    string VehicleProfileId,
    string PrimaryHex,
    string SecondaryHex);

/// <summary>
/// Domain model governing user UI accent theming and editable per-car liveries.
/// Vehicle category/grade and physical properties are never mutable here.
/// </summary>
public sealed class UserAppearancePreferences
{
    private static readonly Regex HexColorPattern = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public static IReadOnlyList<ThemeAccentPreset> AccentPresets { get; } =
    [
        new("racing-red", "Racing Red", "#E10600", "#FF241D"),
        new("papaya", "Papaya Orange", "#FF8000", "#FF9A33"),
        new("silver-teal", "Silver Teal", "#00D2BE", "#2AE8D6"),
        new("cobalt", "Racing Cobalt", "#2563EB", "#427BFF"),
        new("emerald", "British Emerald", "#00A86B", "#18C483"),
        new("champ-gold", "Championship Gold", "#EAB308", "#FACC15")
    ];

    public static IReadOnlyList<(string Name, string PrimaryHex, string SecondaryHex)> LiverySwatches { get; } =
    [
        ("Crimson", "#C8102E", "#5A0614"),
        ("Cobalt", "#155EEF", "#092766"),
        ("Emerald", "#00875A", "#053B2B"),
        ("Papaya", "#E85D04", "#662400"),
        ("Silver", "#64748B", "#1E293B"),
        ("Violet", "#7C3AED", "#3B0764"),
        ("Gold", "#CA8A04", "#5C3D02"),
        ("Cyan", "#0891B2", "#083344")
    ];

    public string ActiveAccentId { get; private set; } = AccentPresets[0].Id;
    public string? CustomAccentHex { get; private set; }
    public Dictionary<string, VehicleLiveryOverride> VehicleLiveries { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public UserAppearancePreferences() { }

    public static UserAppearancePreferences Restore(
        string? activeAccentId,
        string? customAccentHex,
        IEnumerable<VehicleLiveryOverride>? liveries)
    {
        var prefs = new UserAppearancePreferences();
        if (!string.IsNullOrWhiteSpace(activeAccentId) && AccentPresets.Any(p => p.Id == activeAccentId))
        {
            prefs.ActiveAccentId = activeAccentId;
        }

        if (!string.IsNullOrWhiteSpace(customAccentHex) && IsValidHex(customAccentHex))
        {
            prefs.CustomAccentHex = customAccentHex.ToUpperInvariant();
        }

        if (liveries is not null)
        {
            foreach (var l in liveries)
            {
                if (!string.IsNullOrWhiteSpace(l.VehicleProfileId) && IsValidHex(l.PrimaryHex) && IsValidHex(l.SecondaryHex))
                {
                    prefs.VehicleLiveries[l.VehicleProfileId] = new VehicleLiveryOverride(
                        l.VehicleProfileId,
                        l.PrimaryHex.ToUpperInvariant(),
                        l.SecondaryHex.ToUpperInvariant());
                }
            }
        }

        return prefs;
    }

    public ThemeAccentPreset ResolveActiveAccent()
    {
        if (!string.IsNullOrWhiteSpace(CustomAccentHex))
        {
            return new ThemeAccentPreset("custom", "Custom Accent", CustomAccentHex, CustomAccentHex);
        }

        return AccentPresets.FirstOrDefault(p => p.Id == ActiveAccentId) ?? AccentPresets[0];
    }

    public Result<ThemeAccentPreset> SetAccentPreset(string presetId)
    {
        var preset = AccentPresets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
        {
            return Result<ThemeAccentPreset>.Failure("unknown-accent-preset", $"Accent preset '{presetId}' does not exist.");
        }

        ActiveAccentId = preset.Id;
        CustomAccentHex = null;
        return Result<ThemeAccentPreset>.Success(preset);
    }

    public Result<ThemeAccentPreset> SetCustomAccent(string hexColor)
    {
        if (!IsValidHex(hexColor))
        {
            return Result<ThemeAccentPreset>.Failure("invalid-hex", "Accent color must be a valid #RRGGBB hex code.");
        }

        ActiveAccentId = "custom";
        CustomAccentHex = hexColor.ToUpperInvariant();
        return Result<ThemeAccentPreset>.Success(ResolveActiveAccent());
    }

    public Result<VehicleLiveryOverride> SetVehicleLivery(string vehicleProfileId, string primaryHex, string secondaryHex)
    {
        if (string.IsNullOrWhiteSpace(vehicleProfileId))
        {
            return Result<VehicleLiveryOverride>.Failure("invalid-vehicle", "Vehicle profile id is required.");
        }

        if (!IsValidHex(primaryHex) || !IsValidHex(secondaryHex))
        {
            return Result<VehicleLiveryOverride>.Failure("invalid-hex", "Livery colors must be valid #RRGGBB hex codes.");
        }

        var entry = new VehicleLiveryOverride(vehicleProfileId, primaryHex.ToUpperInvariant(), secondaryHex.ToUpperInvariant());
        VehicleLiveries[vehicleProfileId] = entry;
        return Result<VehicleLiveryOverride>.Success(entry);
    }

    public void ResetVehicleLivery(string vehicleProfileId) =>
        VehicleLiveries.Remove(vehicleProfileId);

    public static bool IsValidHex(string? hex) =>
        !string.IsNullOrWhiteSpace(hex) && HexColorPattern.IsMatch(hex.Trim());
}
