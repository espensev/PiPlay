using System.Text.Json.Serialization;
using PiPlay.Theme;

namespace PiPlay.Models;

/// <summary>
/// Root application settings (spec 12.6). Persisted atomically to
/// %LOCALAPPDATA%/PiPlay/settings.json. Browser session/cookies are NOT stored here -
/// the WebView2 user-data folder owns that.
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// Null theme behavior values mean "use the preset default". SettingsService seeds a theme
    /// block once for files saved before the theme model existed (no theme block present).
    /// </summary>
    public const int CurrentSchemaVersion = 5;

    /// <summary>
    /// What settings.json held when PiPlay last read or wrote it. Another version that PiPlay could start
    /// with is not PiPlay's to replace. Null for settings that replace anything. Never stored, like the fields
    /// below: the serializer reads public properties only.
    /// </summary>
    internal string? OnDisk { get; set; }

    /// <summary>The recovery copy seen alongside this file or staged by this session.</summary>
    internal string? KnownRecovery { get; set; }

    // Only accepted profile edits and resets advance this value. Ordinary
    // saves carry it unchanged, even if a different session closes later.
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    internal long ProfileRevision { get; set; }

    internal AppSettings WithProfileRevision(long revision)
    {
        var candidate = (AppSettings)MemberwiseClone();
        candidate.ProfileRevision = revision;
        return candidate;
    }

    /// <summary>There was no settings.json, and nothing is saved yet. Once a file turns up, nothing will be.</summary>
    internal bool HadNoFile { get; set; }

    /// <summary>
    /// settings.json holds a version that PiPlay has not taken over, so nothing is saved. Without
    /// <see cref="OnDisk"/> these are defaults that must never replace it. Otherwise somebody has put it there
    /// since, and <see cref="Services.SettingsService.Save"/> looks each time whether it still is.
    /// </summary>
    internal bool IsStandIn { get; set; }

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string LastUrl { get; set; } = "https://www.youtube.com/";

    /// <summary>
    /// Auto (spec §6.1): automatically start a Video Popout when a /watch video is playing. Off by
    /// default; a missing value deserializes to false, so every existing settings.json loads as Auto off.
    /// </summary>
    public bool AutoPopout { get; set; }

    public WindowSettings MainWindow { get; set; } = new();
    public PlayerSettings Player { get; set; } = new();
    public ThemeSettings Theme { get; set; } = new();
    public List<Profile> Profiles { get; set; } = new();
    public string? ActiveProfileName { get; set; }
}

public sealed class WindowSettings
{
    public bool Topmost { get; set; }
    public PlacementData? Placement { get; set; }
}

public sealed class PlayerSettings
{
    public PlacementData? Placement { get; set; }
    public bool Topmost { get; set; } = true;

    /// <summary>
    /// Global presentation default for new Popout Players. <c>false</c> keeps the Standard watch
    /// page; <c>true</c> opts into the no-crop Focused player surface and overlay controls. It is
    /// off when absent from older settings files. A profile's
    /// <see cref="Profile.Presentation"/> can override it per launch (spec 17).
    /// </summary>
    public bool FocusedPresentation { get; set; }
}

public sealed class ThemeSettings
{
    public string ThemeId { get; set; } = ThemeCatalog.DefaultThemeId;
    public string AccentColor { get; set; } = ThemeCatalog.DefaultAccentColor;

    /// <summary>
    /// How far the accent reaches into the chrome, 0–100 (Settings → Appearance). 0 paints only the
    /// primary action; 50 restores full toolbar glyph accent plus the v0.9.0 wash; 100 keeps those glyphs
    /// full and gives the title bar its strongest wash. A user preference, NOT a preset trait — a preset
    /// switch must not reset it. Missing from an older settings.json → the property initializer keeps
    /// the default, so no schema bump is needed.
    /// </summary>
    public int AccentIntensity { get; set; } = ThemeCatalog.DefaultAccentIntensity;
    public string FadeDelayPreset { get; set; } = ThemeCatalog.DefaultFadeDelayPreset;

    /// <summary>
    /// Corner profile override (docs/Theme_Preset_Differences.md): "theme" (default) follows the selected preset's
    /// radii + native corner mode; "square"/"small"/"round" swap the whole profile (legacy "soft"
    /// normalizes to "round" — both were always DWMWCP_ROUND). A
    /// missing value deserializes to null and sanitizes to "theme", so existing settings.json
    /// files keep preset-owned corners.
    /// </summary>
    public string CornerStyle { get; set; } = ThemeCatalog.DefaultCornerStyle;

    /// <summary>
    /// Behavior OVERRIDES, not final values (docs/Theme_Preset_Differences.md): null = follow the selected
    /// preset's default; the resolver applies preset default → override → normalized. The
    /// property names keep their original JSON spelling for settings back-compat.
    /// </summary>
    public bool? StripAutoHide { get; set; }

    /// <inheritdoc cref="StripAutoHide"/>
    public double? ActiveWindowOpacity { get; set; }

    /// <inheritdoc cref="StripAutoHide"/>
    public double? IdleWindowOpacity { get; set; }
}
