using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Theme;

/// <summary>
/// Effective-behavior resolution (docs/Theme_Preset_Differences.md): preset default → explicit
/// override → normalized. A theme block with null overrides gets the PRESET's behavior, so a
/// hand-edited "themeId": "soft-glass" is translucent without manual slider work. Files without
/// a theme block are seeded to explicit overrides at load (SettingsService), so the theme is
/// never null here and there is no second source to fall back to.
/// </summary>
public static class ThemePreferenceResolver
{
    public static string AccentColor(ThemeSettings? theme) =>
        ThemeCatalog.NormalizeAccentColor(theme?.AccentColor);

    public static int FadeDelayMs(ThemeSettings? theme) =>
        ThemeCatalog.FadeDelayMillisecondsForPreset(theme?.FadeDelayPreset);

    public static bool StripAutoHide(ThemeSettings? theme) =>
        theme?.StripAutoHide ?? ThemeCatalog.PresetFor(theme?.ThemeId).DefaultStripAutoHide;

    public static double ActiveWindowOpacity(ThemeSettings? theme) =>
        WindowOpacityPolicy.Normalize(
            theme?.ActiveWindowOpacity ?? ThemeCatalog.PresetFor(theme?.ThemeId).DefaultActiveWindowOpacity);

    public static double IdleWindowOpacity(ThemeSettings? theme) =>
        WindowOpacityPolicy.Normalize(
            theme?.IdleWindowOpacity ?? ThemeCatalog.PresetFor(theme?.ThemeId).DefaultIdleWindowOpacity);

    public static string CornerStyle(ThemeSettings? theme) =>
        ThemeCatalog.NormalizeCornerStyle(theme?.CornerStyle);

    /// <summary>The effective native (DWM) corner preference: the user's corner-style override
    /// over the selected preset's mode. Explicit data, never an opacity side effect.</summary>
    public static DwmCornerMode DwmCorners(ThemeSettings? theme) =>
        ThemeCatalog.DwmCornersFor(ThemeCatalog.PresetFor(theme?.ThemeId), theme?.CornerStyle);

    /// <summary>The effective control radii: the user's corner-style override over the preset's.</summary>
    public static ThemeRadii Radii(ThemeSettings? theme) =>
        ThemeCatalog.RadiiFor(ThemeCatalog.PresetFor(theme?.ThemeId), theme?.CornerStyle);
}
