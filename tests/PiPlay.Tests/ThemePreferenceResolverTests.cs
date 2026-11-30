using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>
/// Effective-behavior resolution (docs/Theme_Preset_Differences.md): preset default → explicit
/// override → normalized. Files without a theme block are seeded to explicit overrides at load
/// (SettingsService), so the resolver only ever sees a real ThemeSettings.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Logic)]
public class ThemePreferenceResolverTests
{
    [Fact]
    public void Preset_defaults_apply_when_overrides_are_null()
    {
        // A hand-edited "themeId": "soft-glass" with no overrides IS the translucent preset.
        var theme = new ThemeSettings { ThemeId = "soft-glass" };

        var preset = ThemeCatalog.PresetFor("soft-glass");
        Assert.Equal(preset.DefaultActiveWindowOpacity, ThemePreferenceResolver.ActiveWindowOpacity(theme));
        Assert.Equal(preset.DefaultIdleWindowOpacity, ThemePreferenceResolver.IdleWindowOpacity(theme));
        Assert.Equal(preset.DefaultStripAutoHide, ThemePreferenceResolver.StripAutoHide(theme));
        Assert.Equal("theme", ThemePreferenceResolver.CornerStyle(theme));
        Assert.Equal(preset.DwmCorners, ThemePreferenceResolver.DwmCorners(theme));
        Assert.Equal(preset.Radii, ThemePreferenceResolver.Radii(theme));
    }

    [Fact]
    public void Explicit_overrides_win_over_preset_defaults()
    {
        var theme = new ThemeSettings
        {
            ThemeId = "soft-glass",
            FadeDelayPreset = "long",
            ActiveWindowOpacity = 0.6,
            IdleWindowOpacity = 0.5,
            StripAutoHide = false,
            CornerStyle = "square",
        };

        Assert.Equal(0.6, ThemePreferenceResolver.ActiveWindowOpacity(theme));
        Assert.Equal(0.5, ThemePreferenceResolver.IdleWindowOpacity(theme));
        Assert.Equal(2200, ThemePreferenceResolver.FadeDelayMs(theme));
        Assert.False(ThemePreferenceResolver.StripAutoHide(theme));
        Assert.Equal("square", ThemePreferenceResolver.CornerStyle(theme));
        Assert.Equal(DwmCornerMode.Square, ThemePreferenceResolver.DwmCorners(theme));
        Assert.Equal(ThemeCatalog.RadiiFor(ThemeCatalog.PresetFor("soft-glass"), "square"), ThemePreferenceResolver.Radii(theme));
    }

    [Fact]
    public void Invalid_theme_id_resolves_to_sharp_dark_defaults()
    {
        var theme = new ThemeSettings { ThemeId = "hologram" };

        var sharpDark = ThemeCatalog.PresetFor(ThemeCatalog.DefaultThemeId);
        Assert.Equal(sharpDark.DefaultActiveWindowOpacity, ThemePreferenceResolver.ActiveWindowOpacity(theme));
        Assert.Equal(sharpDark.DefaultIdleWindowOpacity, ThemePreferenceResolver.IdleWindowOpacity(theme));
        Assert.Equal(ThemeCatalog.NormalizeAccentColor("not-a-color"),
            ThemePreferenceResolver.AccentColor(new ThemeSettings { AccentColor = "not-a-color" }));
    }
}
