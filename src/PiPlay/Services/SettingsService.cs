using System.IO;
using System.Text.Json;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Services;

/// <summary>
/// Loads/saves <see cref="AppSettings"/> with atomic writes and corruption recovery
/// (spec 12.6, 26.4). Never loses settings to a partial write; a corrupt file is
/// quarantined and defaults are used.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _path;

    public SettingsService(string? path = null) => _path = path ?? AppPaths.SettingsFile;

    public AppSettings Load()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            CleanupOldCorruptFiles();

            if (!File.Exists(_path))
            {
                Log.Info("Settings file not found; starting with defaults.");
                return Sanitize(new AppSettings());
            }

            var json = File.ReadAllText(_path);
            using var document = JsonDocument.Parse(json);
            // Migration seed (presence-based): a file saved before the theme model has no theme
            // block; derive one from the legacy player values so the effective look is unchanged.
            var seededTheme = HasThemeBlock(document.RootElement) ? null : SeedThemeFromLegacy(document.RootElement);
            var rawSchemaVersion = TryReadSchemaVersion(document.RootElement);
            var settings = document.RootElement.Deserialize<AppSettings>(Options);
            if (settings is null)
            {
                Log.Warn("Settings deserialized to null; quarantining and using defaults.");
                Quarantine();
                return Sanitize(new AppSettings());
            }

            return Sanitize(settings, seededTheme, rawSchemaVersion);
        }
        catch (Exception ex)
        {
            Log.Error("Failed to load settings; quarantining and using defaults.", ex);
            Quarantine();
            return Sanitize(new AppSettings());
        }
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            Sanitize(settings);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            AtomicWrite(settings);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Failed to save settings.", ex);
            return false;
        }
    }

    /// <summary>
    /// Reset app state (spec 19): atomically replace settings.json with defaults and drop
    /// stale corrupt-quarantine files. Touches ONLY the settings-file path — never the WebView2
    /// user-data folder or logs — so the user stays signed in to YouTube. Returns the defaults.
    /// </summary>
    public AppSettings Reset()
    {
        var fresh = Sanitize(new AppSettings());
        try
        {
            var dir = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(dir);
            AtomicWrite(fresh);

            foreach (var f in Directory.EnumerateFiles(dir, "*.corrupt.*.json"))
            {
                try { File.Delete(f); } catch { /* best-effort cleanup */ }
            }

            // Drop any orphaned temp left by a crashed AtomicWrite (harmless, but a clean slate).
            var tmp = _path + ".tmp";
            if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { /* best-effort cleanup */ } }

            Log.Info("App state reset to defaults (WebView2 session preserved).");
        }
        catch (Exception ex)
        {
            Log.Error("Failed to reset app state.", ex);
        }
        return fresh;
    }

    /// <summary>
    /// Atomic write (spec 26.4): temp file, durable flush, atomic same-volume swap. Shared by
    /// <see cref="Save"/> and <see cref="Reset"/>. DO NOT use File.Copy or a direct overwrite — a
    /// crash mid-write would leave settings.json half-written. The live file is always either the
    /// previous content or the new content — never absent or partial.
    /// </summary>
    private void AtomicWrite(AppSettings settings)
    {
        var tmp = _path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, settings, Options);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(_path))
            File.Replace(tmp, _path, destinationBackupFileName: null);
        else
            File.Move(tmp, _path);
    }

    private void Quarantine()
    {
        try
        {
            if (File.Exists(_path))
            {
                var dest = $"{_path}.corrupt.{DateTime.Now:yyyyMMdd-HHmmss}.json";
                File.Move(_path, dest);
                Log.Warn($"Quarantined corrupt settings to {Path.GetFileName(dest)}.");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to quarantine corrupt settings.", ex);
        }
    }

    private void CleanupOldCorruptFiles()
    {
        try
        {
            var dir = Path.GetDirectoryName(_path)!;
            foreach (var f in Directory.EnumerateFiles(dir, "*.corrupt.*.json"))
            {
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-30))
                    File.Delete(f);
            }
        }
        catch
        {
            // best-effort cleanup
        }
    }

    /// <summary>Repair nulls and out-of-range values so the rest of the app can trust the model.</summary>
    private static AppSettings Sanitize(
        AppSettings s,
        ThemeSettings? seededTheme = null,
        int? rawSchemaVersion = null)
    {
        s.MainWindow ??= new WindowSettings();
        s.Player ??= new PlayerSettings();
        s.Theme ??= new ThemeSettings();
        s.Profiles ??= new List<Profile>();

        if (string.IsNullOrWhiteSpace(s.LastUrl)) s.LastUrl = "https://www.youtube.com/";
        if (string.IsNullOrWhiteSpace(s.ActiveProfileName)) s.ActiveProfileName = null;
        if (seededTheme is not null)
            s.Theme = seededTheme;
        s.Theme.ThemeId = ThemeCatalog.NormalizeThemeId(s.Theme.ThemeId);
        s.Theme.AccentColor = ThemeCatalog.NormalizeAccentColor(s.Theme.AccentColor);
        s.Theme.FadeDelayPreset = ThemeCatalog.NormalizeFadeDelayPreset(s.Theme.FadeDelayPreset);
        s.Theme.CornerStyle = ThemeCatalog.NormalizeCornerStyle(s.Theme.CornerStyle);
        s.Theme.AccentIntensity = ThemeCatalog.NormalizeAccentIntensity(s.Theme.AccentIntensity);
        s.Theme.ActiveWindowOpacity = NormalizeOptionalOpacity(s.Theme.ActiveWindowOpacity);
        s.Theme.IdleWindowOpacity = NormalizeOptionalOpacity(s.Theme.IdleWindowOpacity);
        // Schema 3/4 -> 5 upgrade: an install whose strip auto-hide had been turned off by an
        // earlier default or session toggle follows the preset again (Fade is always on from schema 5).
        if (rawSchemaVersion is 3 or 4)
        {
            if (s.Theme.StripAutoHide == false) s.Theme.StripAutoHide = null;
        }
        if (s.SchemaVersion < AppSettings.CurrentSchemaVersion) s.SchemaVersion = AppSettings.CurrentSchemaVersion;

        s.Profiles.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.Name));
        foreach (var p in s.Profiles)
        {
            p.Presentation = PopoutPresentationPolicy.NormalizeProfilePresentation(p.Presentation);
            p.AccentColor = ProfileService.NormalizeAccentForStorage(p.AccentColor);
        }
        ProfileAccentService.ReconcileActiveProfile(s);
        return s;
    }

    private static int? TryReadSchemaVersion(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, "schemaVersion", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Number
                && property.Value.TryGetInt32(out var version))
            {
                return version;
            }
        }
        return null;
    }

    private static bool HasThemeBlock(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, "theme", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind != JsonValueKind.Null)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// One-time seed for pre-theme files (docs/Theme_Preset_Differences.md): read the legacy
    /// player values from the RAW file (they are no longer model properties) and pin them as
    /// EXPLICIT theme overrides, so the resolver's preset-default fallback can never change a
    /// migrated user's configured look. Absent keys fall back to the legacy initializers
    /// (cyan accent, 1200 ms, opaque, auto-hide on); values normalize exactly as the old
    /// pre-seed Player sanitization did.
    /// </summary>
    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement.Clone();

    private static ThemeSettings SeedThemeFromLegacy(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("player", out var player)
            || player.ValueKind != JsonValueKind.Object)
        {
            player = EmptyObject;
        }

        return new ThemeSettings
        {
            AccentColor = player.TryGetProperty("pinAccent", out var pinAccent)
                ? AccentColorForLegacyAccent(pinAccent.GetString()) : ThemeCatalog.DefaultAccentColor,
            FadeDelayPreset = player.TryGetProperty("fadeIdleDelayMs", out var delayMs)
                ? FadeDelayPresetForMilliseconds(delayMs.GetInt32()) : ThemeCatalog.DefaultFadeDelayPreset,
            // The legacy model initialized this to true, so a file written before the key existed
            // keeps auto-hide on.
            StripAutoHide = !player.TryGetProperty("stripAutoHide", out var strip) || strip.GetBoolean(),
            ActiveWindowOpacity = player.TryGetProperty("constantWindowOpacity", out var constant)
                ? WindowOpacityPolicy.Normalize(constant.GetDouble()) : WindowOpacityPolicy.Default,
            IdleWindowOpacity = player.TryGetProperty("idleWindowOpacity", out var idle)
                ? WindowOpacityPolicy.Normalize(idle.GetDouble()) : WindowOpacityPolicy.Default,
        };
    }

    /// <summary>Legacy accent key → hex (the pre-theme palette; "cyan" is the default accent).</summary>
    private static string AccentColorForLegacyAccent(string? key)
    {
        var normalized = key?.Trim().ToLowerInvariant();
        return normalized switch
        {
            "violet" => "#9E84F0",
            "green" => "#2DB57F",
            "amber" => "#D69A2E",
            _ => ThemeCatalog.DefaultAccentColor,
        };
    }

    /// <summary>
    /// Legacy fade-delay milliseconds → preset key. v0.15.0 tightened the presets, so the old
    /// ms values (1500/2500/4000) map onto the same key's new value; any other value is "normal".
    /// </summary>
    private static string FadeDelayPresetForMilliseconds(int milliseconds) => milliseconds switch
    {
        1500 or 700 => "short",
        4000 or 2200 => "long",
        _ => "normal",
    };

    private static double? NormalizeOptionalOpacity(double? value) =>
        WindowOpacityPolicy.NormalizeOptional(value);   // one repair rule with the Settings-apply writer
}
