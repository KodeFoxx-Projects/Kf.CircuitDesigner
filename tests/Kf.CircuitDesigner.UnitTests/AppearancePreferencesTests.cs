using Kf.CircuitDesigner.Core.Domain.Preferences;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class AppearancePreferencesTests
{
    [Fact]
    public void SetAccentPreset_SwitchesAccentOnly_AndRejectsUnknownPreset()
    {
        var prefs = new UserAppearancePreferences();
        Assert.Equal("racing-red", prefs.ResolveActiveAccent().Id);

        var ok = prefs.SetAccentPreset("papaya");
        Assert.True(ok.IsSuccess);
        Assert.Equal("#FF8000", prefs.ResolveActiveAccent().AccentHex);

        var bad = prefs.SetAccentPreset("neon-zebra");
        Assert.True(bad.IsFailure);
        Assert.Equal("unknown-accent-preset", bad.ErrorCode);
    }

    [Fact]
    public void SetVehicleLivery_ValidatesHexAndSupportsReset()
    {
        var prefs = new UserAppearancePreferences();

        var bad = prefs.SetVehicleLivery("gt3-endurance", "not-a-hex", "#000000");
        Assert.True(bad.IsFailure);
        Assert.Equal("invalid-hex", bad.ErrorCode);

        var ok = prefs.SetVehicleLivery("gt3-endurance", "#7c3aed", "#3b0764");
        Assert.True(ok.IsSuccess);
        Assert.Equal("#7C3AED", prefs.VehicleLiveries["gt3-endurance"].PrimaryHex);

        prefs.ResetVehicleLivery("gt3-endurance");
        Assert.DoesNotContain("gt3-endurance", prefs.VehicleLiveries.Keys);
    }
}
