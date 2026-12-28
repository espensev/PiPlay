using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Services;

/// <summary>
/// Loads/saves <see cref="AppSettings"/> with atomic writes and corruption recovery
/// (spec 12.6, 26.4). Never loses settings to a partial write; a corrupt file is
/// quarantined and defaults are used. Nobody else's version is replaced, unless PiPlay could not start
/// with it.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    // What the user is told when a change did not reach the file.
    internal const string NotWritten =
        "PiPlay couldn't write settings.json to disk. Check folder permissions and try again.";
    internal const string NotWrittenYet =
        "PiPlay couldn't write settings.json to disk. Your changes stay for now, and PiPlay tries to " +
        "save them again when you close it.";
    internal const string NotSavedThisSession =
        "PiPlay saves nothing until you restart it. The file settings.json could not be read at the start, " +
        "or was put there since then, and PiPlay leaves it as it is.";
    internal const string NotSavedOverAnother =
        "PiPlay saves nothing at the moment. The file settings.json was changed outside PiPlay, and PiPlay " +
        "leaves that version as it is. Restart PiPlay to use it, or delete it to keep what you have here.";

    /// <summary>Why nothing is saved while these settings are a stand-in.</summary>
    internal static string NotSaved(AppSettings standIn) => HasOnlyDefaults(standIn) ? NotSavedThisSession : NotSavedOverAnother;

    // There is a file, and this session never had one of its own: what it could write are defaults.
    private static bool HasOnlyDefaults(AppSettings settings) => settings is { IsStandIn: true, OnDisk: null };

    // A virus scanner or a backup holds a file for a moment. At start nothing is on screen yet, so
    // there is time to wait; a write runs behind a click.
    internal TimeSpan StartPatience { get; init; } = TimeSpan.FromSeconds(2);
    internal TimeSpan WritePatience { get; init; } = TimeSpan.FromMilliseconds(500);

    internal Action BeforeSwap { get; init; } = () => { };   // tests act as another program here
    internal Action? AfterStageOpen { get; init; }

    internal Action? AfterQuarantine { get; init; }
    internal string? ExternalVersion { get; private set; }

    private readonly string _path;
    private bool _writeFailed;
    private (string? Text, Stopwatch Since)? _unsettled;

    public SettingsService(string? path = null) => _path = path ?? AppPaths.SettingsFile;

    /// <summary>
    /// The settings to start with, or null when PiPlay should not start. Whether to go on without a
    /// file that cannot be read is the user's decision.
    /// </summary>
    internal AppSettings? LoadForStart(Func<MessageBoxResult> ask)
    {
        while (true)
        {
            var settings = Load(StartPatience);
            if (!settings.IsStandIn) return settings;
            switch (ask())
            {
                case MessageBoxResult.TryAgain: continue;
                case MessageBoxResult.Continue: return settings;
                default: return null;
            }
        }
    }

    /// <param name="patience">How long to keep trying a file that is there but does not open.</param>
    public AppSettings Load(TimeSpan patience = default)
    {
        var elapsed = Stopwatch.StartNew();
        TimeSpan Remaining() => patience - elapsed.Elapsed;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using var access = Patiently(LockForLoad, Remaining());
            if (access is null)
            {
                // A read-only directory can still contain a readable settings file.
                // Do not recover, quarantine or clean up without the staging lock.
                return Read(Remaining()) is { } readable ? Parse(readable) : StandIn();
            }
            foreach (var files in new[] { Damaged, Displaced })
                DeleteFiles(files, f => File.GetLastWriteTime(f) < DateTime.Now.AddDays(-30));

            Patiently(RecoverTransaction, Remaining());
            DiscardStagingFiles();

            // At most one quarantine per attempt. If another damaged file immediately takes
            // its place, leave it alone and ask. Try Again starts a new budget.
            for (var moved = false; ; moved = true)
            {
                var json = Read(Remaining()) ?? Patiently(TakeUnfinished, Remaining());
                if (json is null)
                {
                    Log.Info("Settings file not found; starting with defaults.");
                    return New();
                }

                AppSettings loaded;
                try { loaded = Parse(json); }
                catch (Exception ex)
                {
                    Log.Error("Settings are damaged.", ex);
                    if (moved || !Quarantine(json, Remaining())) return StandIn();
                    AfterQuarantine?.Invoke();
                    continue;
                }

                // The live file won. A leftover copy here predates this session.
                // An unreadable side file must never quarantine a healthy live file.
                try { if (File.Exists(Unfinished)) loaded.KnownRecovery = File.ReadAllText(Unfinished); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return loaded;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Settings could not be read; using defaults that are not saved.", ex);
            return StandIn();
        }
    }

    private static AppSettings Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        // Migration seed (presence-based): a file saved before the theme model has no theme
        // block; derive one from the legacy player values so the effective look is unchanged.
        var seededTheme = HasThemeBlock(document.RootElement) ? null : SeedThemeFromLegacy(document.RootElement);
        var rawSchemaVersion = TryReadSchemaVersion(document.RootElement);
        var settings = document.RootElement.Deserialize<AppSettings>(Options)
            ?? throw new JsonException("The settings are null.");
        settings.OnDisk = json;
        return Sanitize(settings, seededTheme, rawSchemaVersion);
    }

    private static bool CanStartWith(string json)
    {
        try { return Parse(json) is not null; }
        catch { return false; }
    }

    private static AppSettings StandIn() => Sanitize(new AppSettings { IsStandIn = true });
    private static AppSettings New() => Sanitize(new AppSettings { HadNoFile = true });

    /// <summary>What is in the file, or null when there is none.</summary>
    private string? Read(TimeSpan patience)
    {
        var held = false;
        return Patiently(() =>
        {
            try { return File.ReadAllText(_path); }
            // The program that held it may be putting it back, so a file that goes away is still awaited.
            catch (FileNotFoundException) when (!held) { return null; }
            catch
            {
                held = true;
                throw;
            }
        }, patience);
    }

    /// <summary>
    /// There is no file, but the last save may lie whole beside it: a kill or a power cut came in the middle
    /// of the swap, or another program held the file that is damaged now. Puts it in place and returns what
    /// is in it, or null when there is no such save.
    /// </summary>
    private string? TakeUnfinished()
    {
        if (!File.Exists(Unfinished)) return null;
        var json = File.ReadAllText(Unfinished);
        if (!CanStartWith(json)) return null;   // cut off before the swap, while it was being written
        File.Move(Unfinished, _path);
        Log.Warn("Settings file was missing or damaged; put the one in place that an unfinished save had left.");
        return json;
    }

    /// <param name="wait">
    /// Wait for the file even if the last write failed: the user is told how this one ends, or PiPlay is
    /// closing. Otherwise a file that stays unwritable would cost the wait with every click on Pin.
    /// </param>
    /// <returns>False when the settings did not reach the file.</returns>
    public bool Save(AppSettings settings, bool wait = false) => Save(settings, wait, transactional: false);

    internal bool SaveProfiles(AppSettings settings) => Save(settings, wait: true, transactional: true);

    private bool Save(AppSettings settings, bool wait, bool transactional)
    {
        try
        {
            if (HasOnlyDefaults(settings))   // not written even once the file is gone
            {
                if (settings.HadNoFile && Read(TimeSpan.Zero) is { } version)
                    ExternalVersion = Fingerprint(version);
                return false;
            }

            Sanitize(settings);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var written = AtomicWrite(settings, wait || !_writeFailed, transactional);
            if (!written && !settings.IsStandIn)
                Log.Warn("Settings not saved: settings.json was changed outside PiPlay, and that version stays.");
            settings.IsStandIn = !written;
            return written;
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
    /// user-data folder or logs — so the user stays signed in to YouTube. Returns the defaults, or
    /// null when they did not reach the file.
    /// </summary>
    public AppSettings? Reset()
    {
        var fresh = Sanitize(new AppSettings());
        try
        {
            var dir = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(dir);
            AtomicWrite(fresh, wait: true, transactional: true);
        }
        catch (Exception ex)
        {
            Log.Error("Failed to reset app state.", ex);
            return null;
        }

        foreach (var files in new[] { Damaged, Displaced }) DeleteFiles(files);   // the old settings are in there
        Log.Info("App state reset to defaults (WebView2 session preserved).");
        return fresh;
    }

    // Channels and Windows sessions may share a data root. The lock covers recovery and
    // the whole swap, including retries and cleanup. Windows releases it on process exit.
    private FileStream OwnStagingFiles() => new(_path + ".lock", FileMode.OpenOrCreate,
        FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

    private FileStream? LockForLoad()
    {
        try { return OwnStagingFiles(); }
        catch (UnauthorizedAccessException) { return null; }
    }

    // A new file takes precedence over this session’s defaults even if it stays locked.
    // Give the UI a stable warning key until the actual version can be read.
    private bool KeepNewFile(AppSettings settings, bool discardStage)
    {
        settings.IsStandIn = true;
        ExternalVersion ??= "unreadable";
        if (discardStage) File.Delete(Unfinished);
        if (Read(TimeSpan.Zero) is { } version) ExternalVersion = Fingerprint(version);
        return false;
    }

    private static string Fingerprint(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // Reset and profile changes take effect only when the swap succeeds. The atomic rename
    // consumes .pending, so its presence also tells us which side of the swap a crash was on.
    private bool RecoverTransaction()
    {
        if (File.Exists(Pending) && File.Exists(Previous)) File.Move(Previous, Unfinished);
        return true;
    }

    // Only after recovery, under the staging lock. A .pending file by itself is
    // never a recovery copy, even if a crash left a complete document there.
    private void DiscardStagingFiles()
    {
        try
        {
            File.Delete(Pending);
            File.Delete(Previous);
        }
        catch (Exception ex) { Log.Error("Settings cleanup deferred.", ex); }
    }

    private void Swap(string stage, bool replace)
    {
        BeforeSwap();
        if (stage == Pending && File.Exists(Unfinished)) File.Move(Unfinished, Previous);
        if (replace) File.Replace(stage, _path, destinationBackupFileName: null);
        else File.Move(stage, _path);   // never replaces a file that turns up just now
    }

    private void WriteFlushed(string path, string json)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        AfterStageOpen?.Invoke();
        stream.Write(Encoding.UTF8.GetBytes(json));
        stream.Flush(flushToDisk: true);
    }

    /// <summary>
    /// Atomic write (spec 26.4): temp file, durable flush, atomic same-volume swap.
    /// DO NOT use File.Copy or a direct overwrite — a
    /// crash mid-write would leave settings.json half-written. The live file is always either the
    /// previous content or the new content, never partial. It is gone only for the moment of the swap;
    /// see <see cref="TakeUnfinished"/>.
    /// </summary>
    /// <returns>False when somebody else's version is there; it stays.</returns>
    private bool AtomicWrite(AppSettings settings, bool wait, bool transactional)
    {
        (_writeFailed, _unsettled) = (true, null);
        var elapsed = Stopwatch.StartNew();
        var stageOffset = TimeSpan.Zero;
        TimeSpan Remaining() => wait && WritePatience > TimeSpan.Zero
            ? WritePatience + stageOffset - elapsed.Elapsed
            : TimeSpan.Zero;
        using var access = Patiently(OwnStagingFiles, Remaining);
        var prepClock = Stopwatch.StartNew();
        var candidate = transactional ? settings.WithProfileRevision(NextProfileRevision(settings)) : settings;
        var json = JsonSerializer.Serialize(candidate, Options);
        stageOffset += prepClock.Elapsed;
        bool written;
        try
        {
            var staged = false;
            written = Patiently(() =>
            {
                RecoverTransaction();
                if (settings.HadNoFile && (settings.IsStandIn || File.Exists(_path)))
                    return KeepNewFile(settings, staged && !transactional);
                if (!staged)
                {
                    if (!MayStage(settings)) return false;
                    var stageClock = Stopwatch.StartNew();
                    Stage(settings, json, transactional);
                    stageOffset += stageClock.Elapsed;
                    staged = true;
                }
                return WriteOnce(settings, transactional ? Pending : Unfinished);
            }, Remaining);
        }
        finally
        {
            try
            {
                RecoverTransaction();
                DiscardStagingFiles();
            }
            catch (Exception ex) { Log.Error("Settings recovery deferred.", ex); }
        }
        _writeFailed = false;
        if (written)
        {
            settings.ProfileRevision = candidate.ProfileRevision;
            (settings.OnDisk, settings.HadNoFile, settings.KnownRecovery, ExternalVersion) = (json, false, null, null);
        }
        return written;
    }

    private long NextProfileRevision(AppSettings settings)
    {
        // Reset has no baseline and can replace even an unreadable file.
        // Start with UTC ticks and advance past known revisions even if the
        // clock moved backwards or two transactions share a clock tick.
        var last = settings.ProfileRevision;
        if (settings.OnDisk is null)
        {
            foreach (var path in new[] { _path, Unfinished })
            {
                try { if (File.Exists(path)) last = Math.Max(last, Parse(File.ReadAllText(path)).ProfileRevision); }
                catch (Exception) { /* A damaged or locked file cannot veto Reset. */ }
            }
        }
        return Math.Max(DateTime.UtcNow.Ticks, last == long.MaxValue ? 0 : last + 1);
    }

    // The lock serializes writers, but a session may predate somebody else's
    // entire save. If their only copy is now .tmp, leave it for restart.
    private bool MayStage(AppSettings settings)
    {
        if (settings is { OnDisk: null, HadNoFile: false }) return true;  // unconditional replacement, including Reset
        if (!File.Exists(Unfinished)) return true;
        var copy = File.ReadAllText(Unfinished);
        if (copy == settings.KnownRecovery || copy == settings.OnDisk) return true;
        AppSettings previous;
        try { previous = Parse(copy); }
        catch { return true; }   // An incomplete legacy write cannot be recovered.
        if (settings.ProfileRevision > previous.ProfileRevision) return true;
        // A readable, unchanged live file still authorizes an ordinary update.
        // A locked file throws here and the save retries under the same lock.
        if (settings.OnDisk is not null && Read(TimeSpan.Zero) == settings.OnDisk) return true;
        ExternalVersion = Fingerprint(copy);
        return false;
    }

    private void Stage(AppSettings settings, string json, bool transactional)
    {
        // Never pair a new .pending with debris from a committed reset or edit.
        File.Delete(Previous);

        // An ordinary save can become the next recovery copy. For a profile edit
        // only the last accepted file can. Reset leaves any existing copy alone.
        // Never truncate .tmp: it may be the only complete file left.
        var recovery = transactional ? settings.OnDisk : json;
        if (recovery is not null)
        {
            WriteFlushed(Pending, recovery);
            File.Move(Pending, Unfinished, overwrite: true);
            settings.KnownRecovery = recovery;
        }
        if (transactional) WriteFlushed(Pending, json);
    }

    private bool WriteOnce(AppSettings settings, string stage)
    {
        string? found = null;
        if (File.Exists(_path))
        {
            // It may have appeared while we flushed the candidate. Retry via the same
            // read-only path even if it disappears before the next look.
            if (settings.HadNoFile) return KeepNewFile(settings, stage == Unfinished);
            // While it is open here, nobody can write into it between the comparison and the swap. The swap
            // needs FileShare.Delete, so other programs can still move or delete it: a gap in spec 12.6.
            var replacesAnything = settings is { OnDisk: null, HadNoFile: false };
            using var held = replacesAnything ? null
                : new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            found = held is null ? null : new StreamReader(held).ReadToEnd();
            if (found == settings.OnDisk)
            {
                Swap(stage, replace: true);
                return true;
            }
            if (CanStartWith(found!))
            {
                ExternalVersion = Fingerprint(found!);
                File.Delete(Unfinished);
                return false;
            }
        }

        // Gone, emptied, cut off or mistyped. PiPlay still has what was in it, and the next start would not.
        if (found != settings.OnDisk && !HasSettled(found)) throw new IOException("settings.json is changing.");
        if (found is not null && !MoveAside(found)) throw new IOException("settings.json is being written.");
        Swap(stage, replace: false);
        return true;
    }

    /// <summary>
    /// Whether a file has been gone or spoiled long enough to act on it. Another program may just be putting
    /// its own there: it takes the old one away first, or it begins with an empty one.
    /// </summary>
    private bool HasSettled(string? found)
    {
        if (_unsettled is not { } first || first.Text != found) _unsettled = first = (found, Stopwatch.StartNew());
        return first.Since.Elapsed >= WritePatience * 0.8;   // and time is left to write
    }

    /// <summary>Try again while another program has the file, until <paramref name="patience"/> runs out.</summary>
    private static T Patiently<T>(Func<T> attempt, TimeSpan patience)
    {
        var clock = Stopwatch.StartNew();
        return Patiently(attempt, () => patience - clock.Elapsed);
    }

    private static T Patiently<T>(Func<T> attempt, Func<TimeSpan> remaining)
    {
        for (; ; Thread.Sleep(50))
        {
            try { return attempt(); }
            catch (Exception ex) when (
                ex is UnauthorizedAccessException or IOException && remaining() > TimeSpan.Zero)
            {
                // still held
            }
        }
    }

    /// <summary>Whether the damaged file is out of the way. False when there is still a file in its place.</summary>
    private bool Quarantine(string damaged, TimeSpan patience)
    {
        try { return Patiently(() => MoveAside(damaged), patience); }
        catch (Exception ex)
        {
            Log.Error("Failed to quarantine corrupt settings.", ex);
            return false;
        }
    }

    private bool MoveAside(string damaged)
    {
        if (!File.Exists(_path)) return true;
        // The program that held it may have written it anew, and whole.
        if (File.ReadAllText(_path) != damaged) return false;

        var dest = $"{_path}.corrupt.{DateTime.Now:yyyyMMdd-HHmmss-fff}.json";
        File.Move(_path, dest);
        Log.Warn($"Quarantined corrupt settings to {Path.GetFileName(dest)}.");
        // The 30 days it is kept count from today, not from when PiPlay last wrote it.
        try { File.SetLastWriteTime(dest, DateTime.Now); } catch { /* best effort */ }
        return true;
    }

    // What can lie beside the file.
    private const string Damaged = "*.corrupt.*.json";
    private string Pending => _path + ".pending";
    private string Previous => _path + ".previous";
    private string Unfinished => _path + ".tmp";
    private string Displaced => Path.GetFileName(_path) + "~RF*.TMP";   // Windows' own name for it during a swap

    private void DeleteFiles(string pattern, Func<string, bool>? which = null)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(_path)!, pattern).Where(which ?? (_ => true)))
            {
                try { File.Delete(f); } catch { /* best-effort cleanup */ }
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
