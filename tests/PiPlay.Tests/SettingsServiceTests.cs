using System.IO;
using System.Text.Json;
using System.Windows;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class SettingsServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public SettingsServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "PiPlayTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void An_unreadable_file_that_arrives_after_a_missing_start_blocks_even_later_saves()
    {
        var service = new SettingsService(_path) { WritePatience = TimeSpan.Zero };
        var mine = service.Load();
        using (new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            Assert.False(service.Save(mine));
            Assert.False(File.Exists(_path + ".tmp"));
        }
        File.Delete(_path);
        Assert.False(service.Save(mine));
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void A_second_session_cannot_replace_the_candidate_during_a_swap()
    {
        SaveProfile();
        var other = new SettingsService(_path) { WritePatience = TimeSpan.Zero };
        File.WriteAllText(_path + ".lock", ""); // A power loss may leave the file without an owner.
        var reset = new SettingsService(_path)
        {
            WritePatience = TimeSpan.Zero,
            BeforeSwap = () =>
            {
                var edit = new AppSettings { AutoPopout = true };
                Assert.False(other.SaveProfiles(edit));
                Assert.True(other.Load().IsStandIn);
            },
        };
        Assert.NotNull(reset.Reset());
        var saved = other.Load();
        Assert.False(saved.IsStandIn);
        Assert.Empty(saved.Profiles);
        Assert.False(saved.AutoPopout);
    }

    [Fact]
    public void Load_returns_defaults_when_file_missing()
    {
        var svc = new SettingsService(_path);
        var settings = svc.Load();

        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.NotNull(settings.MainWindow);
        Assert.NotNull(settings.Player);
        Assert.Equal("https://www.youtube.com/", settings.LastUrl);
        Assert.False(settings.AutoPopout);
        Assert.Null(settings.ActiveProfileName);
        Assert.False(settings.Player.FocusedPresentation);
        Assert.Equal(ThemeCatalog.DefaultThemeId, settings.Theme.ThemeId);
        Assert.Equal(ThemeCatalog.DefaultAccentColor, settings.Theme.AccentColor);
        Assert.Equal(ThemeCatalog.DefaultFadeDelayPreset, settings.Theme.FadeDelayPreset);
        Assert.Null(settings.Theme.StripAutoHide);
        Assert.Null(settings.Theme.ActiveWindowOpacity);
        Assert.Null(settings.Theme.IdleWindowOpacity);
        Assert.Equal(ThemeCatalog.DefaultCornerStyle, settings.Theme.CornerStyle);
        Assert.True(svc.Save(settings));
    }

    [Fact]
    public void Save_then_load_roundtrips()
    {
        var svc = new SettingsService(_path);
        var settings = new AppSettings
        {
            LastUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            AutoPopout = true,
            ActiveProfileName = "Lo-fi",
        };
        settings.Player.Topmost = true;
        settings.Player.FocusedPresentation = true;
        settings.Profiles.Add(new Profile
        {
            Name = "Lo-fi",
            Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            AccentColor = "#A78BFA",
        });
        svc.Save(settings);

        Assert.True(File.Exists(_path));
        var loaded = svc.Load();
        Assert.Equal(settings.LastUrl, loaded.LastUrl);
        Assert.True(loaded.AutoPopout);
        Assert.Equal("Lo-fi", loaded.ActiveProfileName);
        Assert.True(loaded.Player.Topmost);
        Assert.True(loaded.Player.FocusedPresentation);
        Assert.Single(loaded.Profiles);
        Assert.Equal("Lo-fi", loaded.Profiles[0].Name);
        Assert.Equal("#A78BFA", loaded.Profiles[0].AccentColor);
    }

    [Fact]
    public void Theme_settings_roundtrip_without_dropping_legacy_player_fields()
    {
        var svc = new SettingsService(_path);
        var settings = new AppSettings();
        settings.Theme = new ThemeSettings
        {
            ThemeId = "soft-glass",
            AccentColor = "#a78bfa",
            FadeDelayPreset = "short",
            StripAutoHide = true,
            ActiveWindowOpacity = 0.82,
            IdleWindowOpacity = 0.5,
            CornerStyle = "ROUND",
        };

        svc.Save(settings);
        var loaded = svc.Load();

        Assert.Equal("soft-glass", loaded.Theme.ThemeId);
        Assert.Equal("#A78BFA", loaded.Theme.AccentColor);
        Assert.Equal("short", loaded.Theme.FadeDelayPreset);
        Assert.True(loaded.Theme.StripAutoHide);
        Assert.Equal(0.82, loaded.Theme.ActiveWindowOpacity);
        Assert.Equal(0.5, loaded.Theme.IdleWindowOpacity);
        Assert.Equal("round", loaded.Theme.CornerStyle);   // normalized on save
    }

    /// <summary>
    /// A hand-edited settings.json cannot hand the theme layer an out-of-range accent dial. The
    /// derivation clamps too, so this is defence in depth — it keeps the REPAIRED value in the file
    /// rather than silently re-clamping a junk value on every read.
    /// </summary>
    [Fact]
    public void Load_repairs_an_out_of_range_accent_intensity()
    {
        var svc = new SettingsService(_path);
        var settings = new AppSettings();
        settings.Theme.AccentIntensity = 4000;

        svc.Save(settings);

        Assert.Equal(100, svc.Load().Theme.AccentIntensity);

        settings.Theme.AccentIntensity = -1;
        svc.Save(settings);

        Assert.Equal(0, svc.Load().Theme.AccentIntensity);
    }

    [Fact]
    public void Legacy_settings_without_theme_seed_theme_from_player_preferences()
    {
        File.WriteAllText(_path,
            "{\"schemaVersion\":2,\"player\":{\"pinAccent\":\"green\",\"fadeAccent\":\"amber\",\"fadeIdleDelayMs\":4000," +
            "\"stripAutoHide\":true,\"constantWindowOpacity\":0.82,\"idleWindowOpacity\":0.44}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        Assert.Equal("#2DB57F", loaded.Theme.AccentColor);   // legacy "green" -> the deepened green
        Assert.Equal("long", loaded.Theme.FadeDelayPreset);
        // The legacy behavior values become EXPLICIT theme overrides at seed time (end-pass
        // review F2): the resolver's preset-default fallback must never change a migrated
        // user's configured look.
        Assert.True(loaded.Theme.StripAutoHide);
        Assert.Equal(0.82, loaded.Theme.ActiveWindowOpacity);
        Assert.Equal(0.44, loaded.Theme.IdleWindowOpacity);
        AssertEffective(loaded, "#2DB57F", 2200, 0.82, 0.44, stripAutoHide: true);

        svc.Save(loaded);
        using var doc = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.True(doc.RootElement.TryGetProperty("theme", out _));
    }

    [Fact]
    public void Legacy_file_written_before_stripAutoHide_existed_keeps_auto_hide_on()
    {
        // The legacy model initialized StripAutoHide to true and the old seed carried that
        // through. A file saved before the key existed must still come up with auto-hide on.
        File.WriteAllText(_path,
            "{\"schemaVersion\":2,\"player\":{\"pinAccent\":\"cyan\",\"fadeIdleDelayMs\":1200}}");

        var loaded = new SettingsService(_path).Load();

        Assert.True(loaded.Theme.StripAutoHide);
        AssertEffective(loaded, "#2BAED0", 1200, 1.0, 1.0, stripAutoHide: true);
    }

    [Fact]
    public void Theme_settings_override_legacy_fields_when_present()
    {
        File.WriteAllText(_path,
            "{\"schemaVersion\":5,\"player\":{\"pinAccent\":\"amber\",\"fadeIdleDelayMs\":2200,\"stripAutoHide\":true," +
            "\"constantWindowOpacity\":0.9,\"idleWindowOpacity\":0.7}," +
            "\"theme\":{\"themeId\":\"minimal\",\"accentColor\":\"4d7ea8\",\"fadeDelayPreset\":\"short\"," +
            "\"stripAutoHide\":false,\"activeWindowOpacity\":0.6,\"idleWindowOpacity\":0.4}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        Assert.Equal("#4D7EA8", ThemePreferenceResolver.AccentColor(loaded.Theme));
        Assert.Equal(700, ThemePreferenceResolver.FadeDelayMs(loaded.Theme));
        Assert.False(ThemePreferenceResolver.StripAutoHide(loaded.Theme));
        Assert.Equal(0.6, ThemePreferenceResolver.ActiveWindowOpacity(loaded.Theme));
        Assert.Equal(0.4, ThemePreferenceResolver.IdleWindowOpacity(loaded.Theme));
    }

    [Fact]
    public void PascalCase_Theme_block_is_preserved_without_seeding_from_legacy_player()
    {
        File.WriteAllText(_path,
            "{\"schemaVersion\":3,\"Player\":{\"PinAccent\":\"amber\",\"FadeDelayMs\":4000}," +
            "\"Theme\":{\"ThemeId\":\"soft-glass\",\"AccentColor\":\"#A78BFA\",\"FadeDelayPreset\":\"short\"}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        Assert.Equal("soft-glass", loaded.Theme.ThemeId);
        Assert.Equal("#A78BFA", loaded.Theme.AccentColor);
        Assert.Equal("short", loaded.Theme.FadeDelayPreset);
    }

    [Fact]
    public void Invalid_theme_values_fall_back_to_safe_defaults()
    {
        File.WriteAllText(_path,
            "{\"theme\":{\"themeId\":\"hologram\",\"accentColor\":\"not-a-color\",\"fadeDelayPreset\":\"forever\"," +
            "\"cornerStyle\":\"dodecagon\",\"activeWindowOpacity\":5.0,\"idleWindowOpacity\":-1.0}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        Assert.Equal(ThemeCatalog.DefaultThemeId, loaded.Theme.ThemeId);
        Assert.Equal(ThemeCatalog.DefaultAccentColor, loaded.Theme.AccentColor);
        Assert.Equal(ThemeCatalog.DefaultFadeDelayPreset, loaded.Theme.FadeDelayPreset);
        Assert.Equal(ThemeCatalog.DefaultCornerStyle, loaded.Theme.CornerStyle);
        // A schema-LESS hand-made file deserializes at the current schema (the C# initializer),
        // so the invalid opacities null out and resolve to preset defaults — only files that
        // explicitly say schemaVersion ≤ 2 (every real pre-upgrade PiPlay file does) get the
        // legacy backfill below.
        Assert.Null(loaded.Theme.ActiveWindowOpacity);
        Assert.Null(loaded.Theme.IdleWindowOpacity);
    }

    [Fact]
    public void Schema3_theme_nulls_resolve_to_preset_defaults()
    {
        // Same content at schema 3: nulls are deliberate "follow the preset" values — a
        // hand-edited soft-glass file is translucent without manual slider work (review F2).
        File.WriteAllText(_path,
            "{\"schemaVersion\":3,\"player\":{\"constantWindowOpacity\":0.8,\"idleWindowOpacity\":0.7," +
            "\"stripAutoHide\":false},\"theme\":{\"themeId\":\"soft-glass\",\"accentColor\":\"#A78BFA\"}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        Assert.Null(loaded.Theme.ActiveWindowOpacity);
        Assert.Null(loaded.Theme.IdleWindowOpacity);
        Assert.Null(loaded.Theme.StripAutoHide);
        var preset = ThemeCatalog.PresetFor("soft-glass");
        Assert.Equal(preset.DefaultActiveWindowOpacity, ThemePreferenceResolver.ActiveWindowOpacity(loaded.Theme));
        Assert.Equal(preset.DefaultIdleWindowOpacity, ThemePreferenceResolver.IdleWindowOpacity(loaded.Theme));
        Assert.True(ThemePreferenceResolver.StripAutoHide(loaded.Theme));
    }

    [Fact]
    public void Schema3_file_with_explicit_theme_keeps_its_effective_values()
    {
        File.WriteAllText(_path,
            "{\"schemaVersion\":3,\"player\":{\"fadeEnabled\":false,\"pinAccent\":\"amber\",\"fadeIdleDelayMs\":2500," +
            "\"constantWindowOpacity\":0.9,\"idleWindowOpacity\":0.7,\"stripAutoHide\":true}," +
            "\"theme\":{\"themeId\":\"minimal\",\"accentColor\":\"4d7ea8\",\"fadeDelayPreset\":\"long\"," +
            "\"activeWindowOpacity\":0.6,\"idleWindowOpacity\":0.4}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        AssertEffective(loaded, "#4D7EA8", 2200, 0.6, 0.4,
            stripAutoHide: ThemeCatalog.PresetFor("minimal").DefaultStripAutoHide);
    }

    [Fact]
    public void Schema4_unlock_applies_and_keeps_the_rest_of_the_effective_values()
    {
        File.WriteAllText(_path,
            "{\"schemaVersion\":4,\"player\":{\"fadeEnabled\":false,\"pinAccent\":\"violet\",\"fadeIdleDelayMs\":1500," +
            "\"constantWindowOpacity\":0.8,\"idleWindowOpacity\":0.55,\"stripAutoHide\":false}," +
            "\"theme\":{\"themeId\":\"sharp-dark\",\"accentColor\":\"9e84f0\",\"fadeDelayPreset\":\"short\"," +
            "\"stripAutoHide\":false,\"activeWindowOpacity\":0.75,\"idleWindowOpacity\":0.5}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        // The documented 3/4 unlock resets a manually disabled strip auto-hide to the preset
        // default; everything else the user configured keeps its effective value.
        AssertEffective(loaded, "#9E84F0", 700, 0.75, 0.5,
            stripAutoHide: ThemeCatalog.PresetFor("sharp-dark").DefaultStripAutoHide);
    }

    [Fact]
    public void Current_schema_file_keeps_its_effective_values()
    {
        File.WriteAllText(_path,
            "{\"schemaVersion\":5,\"player\":{\"topmost\":false,\"focusedPresentation\":true}," +
            "\"theme\":{\"themeId\":\"soft-glass\",\"accentColor\":\"#A78BFA\",\"fadeDelayPreset\":\"normal\"," +
            "\"stripAutoHide\":false,\"activeWindowOpacity\":0.62,\"idleWindowOpacity\":0.48}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        AssertEffective(loaded, "#A78BFA", 1200, 0.62, 0.48, stripAutoHide: false);
        // A schema-5 file saves back without picking up any migration behavior.
        svc.Save(loaded);
        AssertEffective(svc.Load(), "#A78BFA", 1200, 0.62, 0.48, stripAutoHide: false);
    }

    [Fact]
    public void Unknown_settings_json_keys_are_dropped_on_save()
    {
        // Retired keys (compactMode, profile mode, the legacy player mirrors) must not be
        // carried forward forever: there is no extension data, so the next save drops them.
        File.WriteAllText(_path,
            "{\"schemaVersion\":5,\"futureRoot\":{\"enabled\":true},\"player\":{\"compactMode\":true,\"pinAccent\":\"cyan\",\"futurePlayer\":42}," +
            "\"theme\":{\"themeId\":\"sharp-dark\",\"accentColor\":\"#2D6F8F\",\"futureTheme\":\"kept\"}," +
            "\"profiles\":[{\"name\":\"P\",\"url\":\"https://www.youtube.com/watch?v=dQw4w9WgXcQ\",\"mode\":\"compact\",\"fadeEnabled\":false}]}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();
        Assert.Equal("sharp-dark", loaded.Theme.ThemeId);   // still loads fine
        svc.Save(loaded);

        using var doc = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.False(doc.RootElement.TryGetProperty("futureRoot", out _));
        Assert.False(doc.RootElement.GetProperty("player").TryGetProperty("compactMode", out _));
        Assert.False(doc.RootElement.GetProperty("player").TryGetProperty("pinAccent", out _));
        Assert.False(doc.RootElement.GetProperty("player").TryGetProperty("futurePlayer", out _));
        Assert.False(doc.RootElement.GetProperty("theme").TryGetProperty("futureTheme", out _));
        Assert.False(doc.RootElement.GetProperty("profiles")[0].TryGetProperty("mode", out _));
        Assert.False(doc.RootElement.GetProperty("profiles")[0].TryGetProperty("fadeEnabled", out _));
    }

    [Fact]
    public void Corrupt_file_is_quarantined_and_defaults_returned()
    {
        File.WriteAllText(_path, "{ this is not valid json ]]]");
        var svc = new SettingsService(_path);

        var settings = svc.Load();

        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        // The bad file was renamed aside, not left in place to break the next load.
        var quarantined = Directory.GetFiles(_dir, "*.corrupt.*.json");
        Assert.Single(quarantined);
        Assert.True(svc.Save(settings));
    }

    // --- A file that is there, but does not open or cannot be moved ---

    private byte[] SaveProfile()
    {
        Assert.True(new SettingsService(_path).Save(new AppSettings
        {
            Profiles = { new Profile { Name = "Saved", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ" } },
        }));
        return File.ReadAllBytes(_path);
    }

    /// <summary>Another program has the file, and shares only this much of it.</summary>
    private FileStream Hold(FileShare share = FileShare.None) => new(_path, FileMode.Open, FileAccess.Read, share);

    private string? OnlyProfile() => Assert.Single(new SettingsService(_path).Load().Profiles).Name;

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)]   // it could be moved, though nobody has seen what is in it
    public void A_file_that_does_not_open_is_neither_moved_nor_overwritten(FileShare share)
    {
        var before = SaveProfile();
        var svc = new SettingsService(_path);
        AppSettings standIn;
        using (Hold(share)) standIn = svc.Load();
        Assert.Empty(standIn.Profiles);

        // The file opens again, and still holds what PiPlay never saw.
        Assert.False(svc.Save(standIn));

        Assert.Equal(before, File.ReadAllBytes(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void A_damaged_file_that_cannot_be_moved_aside_is_not_overwritten()
    {
        const string damaged = "{ this is not valid json ]]]";
        File.WriteAllText(_path, damaged);
        var svc = new SettingsService(_path);
        AppSettings standIn;
        using (Hold(FileShare.Read)) standIn = svc.Load();

        Assert.True(standIn.IsStandIn);   // so the user is asked
        Assert.False(svc.Save(standIn));

        Assert.Equal(damaged, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PiPlay_waits_for_a_program_that_lets_go_of_the_file(bool write)
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.FromSeconds(20) };
        var held = Hold();
        var letGo = Task.Run(async () =>
        {
            await Task.Delay(200);
            held.Dispose();
        });

        if (write) Assert.True(svc.Save(new AppSettings { Profiles = { new Profile { Name = "New" } } }));
        else Assert.Equal("Saved", Assert.Single(svc.Load(TimeSpan.FromSeconds(20)).Profiles).Name);

        await letGo;
        Assert.Equal(write ? "New" : "Saved", OnlyProfile());
    }

    [Theory]
    [InlineData("missing", false)]
    [InlineData("missing", true)]
    [InlineData("damaged", false)]
    [InlineData("damaged", true)]
    [InlineData("whole", false)]
    [InlineData("whole", true)]
    public void A_file_put_there_while_PiPlay_runs_is_not_replaced(string atStart, bool savedBefore)
    {
        if (atStart == "damaged") File.WriteAllText(_path, "{");
        if (atStart == "whole") Assert.True(new SettingsService(_path).Save(new AppSettings()));
        var svc = new SettingsService(_path);
        var settings = svc.Load();
        settings.Profiles.Add(new Profile { Name = "Mine" });
        if (savedBefore) Assert.True(svc.Save(settings));
        var restored = SaveProfile();

        Assert.False(svc.Save(settings));
        Assert.False(svc.Save(settings));

        Assert.True(settings.IsStandIn);           // so the user is told
        Assert.Equal(restored, File.ReadAllBytes(_path));
        Assert.DoesNotContain(_path + ".tmp", Directory.GetFiles(_dir));

        File.Delete(_path);
        if (savedBefore || atStart == "whole")     // gone again: what PiPlay has is all there is
        {
            Assert.True(svc.Save(settings));
            Assert.False(settings.IsStandIn);
            Assert.Equal("Mine", OnlyProfile());
        }
        else                                       // PiPlay never had it, and a new one may be on its way
        {
            Assert.False(svc.Save(settings));
            Assert.DoesNotContain(Directory.GetFiles(_dir), f => !f.Contains(".corrupt."));
        }
    }

    private const string Theirs = "{\"schemaVersion\":5,\"profiles\":[{\"name\":\"Theirs\"}]}";

    /// <summary>What another program does to the file, as soon as PiPlay does not have it open.</summary>
    private static void Insist(Action does)
    {
        for (; ; Thread.Sleep(5))
        {
            try { does(); return; }
            catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"schemaVersion\":5,\"prof")]
    public void Even_the_beginning_of_a_file_is_worth_more_than_defaults(string beginning)
    {
        var svc = new SettingsService(_path);
        var settings = svc.Load();
        File.WriteAllText(_path, beginning);

        Assert.False(svc.Save(settings, wait: true));

        Assert.True(settings.IsStandIn);
        Assert.Equal(beginning, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("empties the old one first")]
    [InlineData("takes the old one away first")]
    public async Task A_version_that_another_program_is_just_putting_there_stays(string how)
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.FromSeconds(20) };
        var settings = svc.Load();
        if (how == "empties the old one first") File.WriteAllText(_path, "");
        else File.Delete(_path);
        var other = Task.Run(async () =>
        {
            await Task.Delay(300);
            Insist(() => File.WriteAllText(_path, Theirs));
        });

        Assert.False(svc.Save(settings));

        await other;
        Assert.Equal(Theirs, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task A_file_that_keeps_changing_is_left_to_the_program_that_writes_it()
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.FromSeconds(1) };
        var settings = svc.Load();
        File.WriteAllText(_path, "{");
        using var done = new CancellationTokenSource();
        var other = Task.Run(() =>
        {
            for (var text = "{ "; !done.IsCancellationRequested; text += " ", Thread.Sleep(50))
                Insist(() => File.WriteAllText(_path, text));
        });

        Assert.False(svc.Save(settings));

        done.Cancel();
        await other;
        Assert.False(settings.IsStandIn);   // a write that failed, and the next one makes it good
        Assert.StartsWith("{ ", File.ReadAllText(_path));
        Assert.True(svc.Save(settings, wait: true));
        Assert.Equal("Saved", OnlyProfile());
    }

    [Fact]
    public void How_long_a_file_has_been_spoiled_counts_anew_with_every_save()
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.FromSeconds(1) };
        var settings = svc.Load();
        File.WriteAllText(_path, "{");
        using (Hold(FileShare.Read)) Assert.False(svc.Save(settings));   // it cannot go aside

        Assert.False(svc.Save(settings));                                // a click on Pin, and no time to look twice
        Assert.True(svc.Save(settings, wait: true));

        Assert.Equal("Saved", OnlyProfile());
    }

    [Theory]
    [InlineData("gone", true)]
    [InlineData("spoiled", true)]
    [InlineData("as PiPlay left it", false)]
    [InlineData("none at the start", false)]
    public void Only_a_file_that_is_gone_or_spoiled_costs_a_wait(string file, bool waits)
    {
        if (file != "none at the start") SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.FromSeconds(2) };
        var settings = svc.Load();
        if (file == "gone") File.Delete(_path);
        if (file == "spoiled") File.WriteAllText(_path, "{");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(svc.Save(settings));

        Assert.Equal(waits, clock.Elapsed.TotalSeconds >= 1.6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("\0\0\0\0")]                                              // what a power cut can leave
    [InlineData("{\"schemaVersion\":5,\"profiles\":[{\"name\":\"Mi")]        // cut off
    [InlineData("{\"schemaVersion\":5 \"profiles\":[{\"name\":\"Mine\"}]}")]   // edited by hand, a comma missing
    public void A_file_that_is_spoiled_while_PiPlay_runs_goes_aside_and_the_profiles_stay(string spoiled)
    {
        SaveProfile();
        var svc = new SettingsService(_path);
        var settings = svc.Load();
        File.WriteAllText(_path, spoiled);

        Assert.True(svc.Save(settings));

        Assert.Equal("Saved", OnlyProfile());
        var aside = Assert.Single(Directory.GetFiles(_dir), f => f != _path);
        Assert.Contains(".corrupt.", aside);
        Assert.Equal(spoiled, File.ReadAllText(aside));
    }

    [Fact]
    public void Two_files_that_are_spoiled_within_a_second_both_go_aside()
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.FromMilliseconds(50) };
        var settings = svc.Load();

        foreach (var spoiled in new[] { "", "{" })
        {
            File.WriteAllText(_path, spoiled);
            Assert.True(svc.Save(settings));
        }

        Assert.Equal(["", "{"], Directory.GetFiles(_dir, "*.corrupt.*.json").Order(StringComparer.Ordinal).Select(File.ReadAllText));
    }

    [Theory]
    [InlineData("spoiled")]
    [InlineData("deleted")]
    public void Slow_staging_flush_does_not_consume_settle_patience(string kind)
    {
        SaveProfile();
        var svc = new SettingsService(_path)
        {
            WritePatience = TimeSpan.FromMilliseconds(50),
            AfterStageOpen = () => Thread.Sleep(120),
        };
        var settings = svc.Load();
        if (kind == "spoiled") File.WriteAllText(_path, "{");
        else File.Delete(_path);

        Assert.True(svc.Save(settings));
        Assert.Equal("Saved", OnlyProfile());
    }

    [Fact]
    public void A_spoiled_file_that_cannot_go_aside_is_not_written_over()
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.Zero };
        var settings = svc.Load();
        File.WriteAllText(_path, "{");

        using (Hold(FileShare.Read)) Assert.False(svc.Save(settings));

        Assert.False(settings.IsStandIn);   // a write that failed, and the next one makes it good
        Assert.Equal("{", File.ReadAllText(_path));
        Assert.True(svc.Save(settings));
        Assert.Equal("Saved", OnlyProfile());
    }

    [Fact]
    public void A_file_that_turns_up_just_as_PiPlay_creates_its_own_stays()
    {
        const string restored = "{\"schemaVersion\":5,\"profiles\":[{\"name\":\"Restored\"}]}";
        var svc = new SettingsService(_path) { BeforeSwap = () => File.WriteAllText(_path, restored) };
        var settings = svc.Load();

        Assert.False(svc.Save(settings, wait: true));

        Assert.Equal(restored, File.ReadAllText(_path));
    }

    // --- PiPlay ends while it saves. A kill between the two steps of the swap leaves exactly these files. ---

    [Fact]
    public void A_save_that_was_cut_off_in_the_swap_is_finished_at_the_next_start()
    {
        SaveProfile();
        File.Move(_path, _path + ".tmp");
        var displaced = _path + "~RF31d7a4.TMP";
        File.WriteAllText(displaced, "{}");
        var svc = new SettingsService(_path);

        var settings = svc.LoadForStart(() => throw new InvalidOperationException("The user was asked."));

        Assert.Equal("Saved", Assert.Single(settings!.Profiles).Name);
        Assert.Equal([_path, displaced], Directory.GetFiles(_dir).Order(StringComparer.Ordinal));
        Assert.True(svc.Save(settings));
        File.SetLastWriteTime(displaced, DateTime.Now.AddDays(-31));
        Assert.Equal("Saved", OnlyProfile());
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData(FileShare.Read, 1)]     // another program still has the file that it emptied
    [InlineData(FileShare.None, 1)]
    [InlineData(FileShare.Read, 2)]     // and has it at the first of the next starts, too
    public void The_last_save_is_taken_up_at_the_next_start_that_finds_the_file_spoiled(FileShare share, int starts)
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.Zero, StartPatience = TimeSpan.Zero };
        var settings = svc.Load();
        settings.Profiles[0].Name = "Renamed";
        using (new FileStream(_path, FileMode.Create, FileAccess.Write, share)) Assert.False(svc.Save(settings, wait: true));
        if (starts == 2)
        {
            using var held = Hold(FileShare.Read);
            Assert.True(svc.LoadForStart(() => MessageBoxResult.Continue)!.IsStandIn);
        }

        var next = svc.LoadForStart(() => throw new InvalidOperationException("The user was asked."))!;

        Assert.Equal("Renamed", Assert.Single(next.Profiles).Name);
        Assert.Equal("Renamed", OnlyProfile());
        Assert.Contains(".corrupt.", Assert.Single(Directory.GetFiles(_dir), f => f != _path));
    }

    [Fact]
    public async Task An_unfinished_save_that_another_program_holds_is_awaited()
    {
        SaveProfile();
        File.Move(_path, _path + ".tmp");
        var held = new FileStream(_path + ".tmp", FileMode.Open, FileAccess.Read, FileShare.None);
        var letGo = Task.Run(async () =>
        {
            await Task.Delay(200);
            held.Dispose();
        });

        var settings = new SettingsService(_path).Load(TimeSpan.FromSeconds(20));

        await letGo;
        Assert.Equal("Saved", Assert.Single(settings.Profiles).Name);
    }

    [Theory]
    [InlineData(false, "{\"schemaVersion\":5,\"profiles\":[{\"name\":\"Unf", 0)]             // cut off while it was written
    [InlineData(true, "{\"schemaVersion\":5,\"profiles\":[{\"name\":\"Unfinished\"}]}", 1)]   // the swap never began
    public void What_did_not_get_as_far_as_the_swap_does_not_count(bool hasFile, string unfinished, int profiles)
    {
        if (hasFile) SaveProfile();
        File.WriteAllText(_path + ".tmp", unfinished);

        var settings = new SettingsService(_path).Load();

        Assert.Equal(Enumerable.Repeat("Saved", profiles), settings.Profiles.Select(p => p.Name));
        Assert.False(settings.IsStandIn);
        Assert.Empty(Directory.GetFiles(_dir, "*.corrupt.*"));   // half a save is not the user's damaged file
    }

    [Theory]
    [InlineData("writes into it", true)]
    [InlineData("deletes it", false)]                    // PiPlay's own file takes its place
    [InlineData("moves another over it", true)]
    [InlineData("exchanges it as PiPlay does", false)]   // the gap in spec 12.6; some ways to move a file pass too
    public void Between_the_last_look_at_the_file_and_the_swap_another_program(string does, bool isRefused)
    {
        SaveProfile();
        var other = Path.Combine(_dir, "other");
        File.WriteAllText(other, "Somebody else's");
        Exception? refused = null;
        var svc = new SettingsService(_path)
        {
            BeforeSwap = () => refused = Record.Exception(() =>
            {
                switch (does)
                {
                    case "writes into it": File.WriteAllText(_path, "Somebody else's"); break;
                    case "deletes it": File.Delete(_path); break;
                    case "moves another over it": File.Move(other, _path, overwrite: true); break;
                    default: File.Replace(other, _path, null); break;
                }
            }),
        };
        var settings = svc.Load();
        settings.Profiles[0].Name = "New";

        var saved = svc.Save(settings, wait: true);

        Assert.Equal((isRefused, true), (refused is not null, saved));   // refused: the other program knows
        Assert.Equal("New", OnlyProfile());
    }

    [Fact]
    public void A_file_that_was_removed_while_PiPlay_runs_is_written_again()
    {
        SaveProfile();
        var svc = new SettingsService(_path);
        var settings = svc.Load();
        File.Delete(_path);

        Assert.True(svc.Save(settings));

        Assert.Equal("Saved", OnlyProfile());
    }

    [Fact]
    public void Defaults_create_the_file_once_and_replace_their_own_from_then_on()
    {
        var svc = new SettingsService(_path);
        var settings = svc.Load();

        Assert.True(svc.Save(settings));
        settings.Profiles.Add(new Profile { Name = "First" });
        Assert.True(svc.Save(settings));

        Assert.Equal("First", OnlyProfile());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_held_file_that_goes_away_is_awaited(bool comesBack)
    {
        // The way many programs save: open, delete, write anew.
        var before = SaveProfile();
        var svc = new SettingsService(_path);
        var held = Hold(FileShare.Delete);
        var other = Task.Run(async () =>
        {
            await Task.Delay(150);
            File.Delete(_path);
            held.Dispose();
            await Task.Delay(300);
            if (comesBack) File.WriteAllBytes(_path, before);
        });

        var settings = svc.Load(TimeSpan.FromSeconds(comesBack ? 20 : 1));

        await other;
        Assert.Equal(!comesBack, settings.IsStandIn);   // not back: the user is asked
        Assert.Equal(comesBack ? ["Saved"] : [], settings.Profiles.Select(p => p.Name));
    }

    [Fact]
    public void A_file_that_stays_unwritable_costs_the_wait_once()
    {
        SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.FromMilliseconds(400) };
        var settings = svc.Load();
        TimeSpan Refused(bool wait = false)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.False(svc.Save(settings, wait));
            return clock.Elapsed;
        }

        using (Hold())
        {
            Assert.InRange(Refused().TotalMilliseconds, 400, 10_000);
            Assert.InRange(Refused().TotalMilliseconds, 0, 300);
            Assert.InRange(Refused(wait: true).TotalMilliseconds, 400, 10_000);   // worth it: the user is told
        }

        Assert.True(svc.Save(settings));
        using (Hold()) Assert.InRange(Refused().TotalMilliseconds, 400, 10_000);     // it worked in between
    }

    [Fact]
    public async Task A_damaged_file_is_moved_aside_once_the_other_program_lets_go()
    {
        File.WriteAllText(_path, "{");
        var svc = new SettingsService(_path);
        var held = Hold(FileShare.Read);
        var letGo = Task.Run(async () =>
        {
            await Task.Delay(200);
            held.Dispose();
        });

        Assert.False(svc.Load(TimeSpan.FromSeconds(20)).IsStandIn);

        await letGo;
        Assert.Contains(".corrupt.", Assert.Single(Directory.GetFiles(_dir)));
    }

    [Fact]
    public async Task A_damaged_file_that_is_written_anew_meanwhile_is_not_moved_aside()
    {
        var whole = SaveProfile();
        File.WriteAllText(_path, "{");
        var svc = new SettingsService(_path) { StartPatience = TimeSpan.FromSeconds(20) };
        var held = Hold(FileShare.ReadWrite);   // it can be read and written, not moved
        var other = Task.Run(async () =>
        {
            await Task.Delay(200);
            using (var write = new FileStream(_path, FileMode.Open, FileAccess.Write, FileShare.Read))
            {
                write.SetLength(0);
                write.Write(whole);
            }
            held.Dispose();
        });

        var settings = svc.LoadForStart(() => MessageBoxResult.TryAgain);

        await other;
        Assert.Equal("Saved", Assert.Single(settings!.Profiles).Name);
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void A_damaged_file_is_kept_for_thirty_days_from_the_day_it_was_moved_aside()
    {
        File.WriteAllText(_path, "{");
        File.SetLastWriteTime(_path, DateTime.Now.AddDays(-40));   // PiPlay last wrote it then
        var svc = new SettingsService(_path);

        svc.Load();
        svc.Load();

        var aside = Assert.Single(Directory.GetFiles(_dir));
        File.SetLastWriteTime(aside, DateTime.Now.AddDays(-31));
        svc.Load();
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task At_start_PiPlay_waits_for_a_program_that_lets_go_before_it_asks()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), new SettingsService(_path).StartPatience);
        SaveProfile();
        var held = Hold();
        var letGo = Task.Run(async () =>
        {
            await Task.Delay(200);
            held.Dispose();
        });

        var settings = new SettingsService(_path) { StartPatience = TimeSpan.FromSeconds(20) }
            .LoadForStart(() => throw new InvalidOperationException("The user was asked."));

        await letGo;
        Assert.Equal("Saved", Assert.Single(settings!.Profiles).Name);
    }

    [Theory]
    [InlineData(MessageBoxResult.TryAgain, 2)]
    [InlineData(MessageBoxResult.Continue, 1)]
    [InlineData(MessageBoxResult.Cancel, 1)]
    public void At_start_the_user_decides_about_a_file_that_does_not_open(MessageBoxResult answer, int questions)
    {
        SaveProfile();
        var svc = new SettingsService(_path) { StartPatience = TimeSpan.Zero };
        using var held = Hold();
        var asked = 0;

        var settings = svc.LoadForStart(() =>
        {
            if (++asked == 2) held.Dispose();
            return answer;
        });

        Assert.Equal(questions, asked);
        if (answer == MessageBoxResult.Cancel) Assert.Null(settings);
        else Assert.Equal(answer == MessageBoxResult.Continue, settings!.IsStandIn);
        if (answer == MessageBoxResult.TryAgain) Assert.Equal("Saved", Assert.Single(settings!.Profiles).Name);
    }

    [Theory]
    [InlineData("whole")]
    [InlineData("missing")]
    [InlineData("damaged")]
    public void At_start_nothing_is_asked_while_no_settings_are_at_risk(string file)
    {
        if (file == "whole") SaveProfile();
        if (file == "damaged") File.WriteAllText(_path, "{");
        var svc = new SettingsService(_path);

        var settings = svc.LoadForStart(() => throw new InvalidOperationException("The user was asked."));

        Assert.True(svc.Save(settings!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_only_whole_profile_survives_an_interrupted_second_ordinary_save(bool interrupt)
    {
        var original = SaveProfile();
        var opens = 0;
        var svc = new SettingsService(_path)
        {
            WritePatience = TimeSpan.Zero,
            AfterStageOpen = () =>
            {
                if (++opens == 2 && interrupt) throw new IOException("Interrupted before writing a byte");
            },
        };
        var mine = svc.Load();
        var recovery = _path + ".tmp";
        using (new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.False(svc.Save(mine));
            Assert.Equal(original, File.ReadAllBytes(recovery));
            Assert.False(svc.Save(mine));
            Assert.Equal(2, opens);
        }

        var left = File.ReadAllBytes(recovery);
        Assert.False(File.Exists(_path + ".pending"));
        Assert.Equal("Saved", OnlyProfile());
        Assert.Equal(original, left);
        Assert.Equal(original, File.ReadAllBytes(_path));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void An_older_session_cannot_lose_or_resurrect_profiles_in_another_sessions_save(bool reset, bool edit, bool staleFirst)
    {
        if (reset) SaveProfile();
        else Assert.True(new SettingsService(_path).Save(new AppSettings()));
        var stale = new SettingsService(_path).Load();
        var other = new SettingsService(_path) { WritePatience = TimeSpan.Zero };
        var current = other.Load();
        if (reset) current = other.Reset()!;
        else
        {
            current.Profiles.Add(new Profile { Name = "New" });
            Assert.True(other.SaveProfiles(current));
        }

        var latest = File.ReadAllBytes(_path);
        var accepted = current.ProfileRevision;
        Assert.True(accepted > stale.ProfileRevision);
        current = other.Load();
        Assert.Equal(accepted, current.ProfileRevision);
        using (new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            if (!staleFirst)
            {
                Assert.False(other.Save(current));
                Assert.Equal(latest, File.ReadAllBytes(_path + ".tmp"));
            }
            var closing = new SettingsService(_path) { WritePatience = TimeSpan.Zero };
            if (edit)
            {
                stale.Profiles.Add(new Profile { Name = "Rejected" });
                Assert.False(closing.SaveProfiles(stale));
                Assert.True(stale.ProfileRevision < accepted);
            }
            else Assert.False(closing.Save(stale));
            if (staleFirst) Assert.False(other.Save(current));
        }
        var restarted = other.Load();
        Assert.Equal(reset ? [] : ["New"], restarted.Profiles.Select(p => p.Name));
        Assert.Equal(latest, File.ReadAllBytes(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_session_that_started_empty_cannot_replace_an_interrupted_first_save(bool edit)
    {
        var service = new SettingsService(_path);
        var stale = service.Load();
        var original = SaveProfile();
        File.Move(_path, _path + ".tmp");
        if (edit) stale.Profiles.Add(new Profile { Name = "Rejected" });
        Assert.False(edit ? service.SaveProfiles(stale) : service.Save(stale));
        Assert.Equal("Saved", OnlyProfile());
        Assert.Equal(original, File.ReadAllBytes(_path));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    public void Restart_ignores_even_a_complete_save_that_never_replaced_the_recovery_copy(string pending)
    {
        var original = SaveProfile();
        File.Move(_path, _path + ".tmp");
        File.WriteAllText(_path + ".pending", pending);

        Assert.Equal("Saved", OnlyProfile());
        Assert.Equal(original, File.ReadAllBytes(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Only_a_complete_retry_can_replace_the_recovery_copy_while_another_session_waits()
    {
        var original = SaveProfile();
        var mine = new SettingsService(_path).Load();
        File.Move(_path, _path + ".tmp");
        var other = new SettingsService(_path) { WritePatience = TimeSpan.Zero };
        var opens = 0;
        var svc = new SettingsService(_path)
        {
            AfterStageOpen = () =>
            {
                if (++opens != 1) return;
                Assert.Null(other.Reset());
                Assert.True(other.Load().IsStandIn);
                Assert.Equal(original, File.ReadAllBytes(_path + ".tmp"));
                throw new IOException("First attempt failed");
            },
        };
        mine.AutoPopout = true;
        using (new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.False(svc.Save(mine, wait: true));
            Assert.Equal(2, opens);
            Assert.False(File.Exists(_path + ".pending"));
        }
        var recovered = other.Load();
        Assert.True(recovered.AutoPopout);
        Assert.Equal("Saved", Assert.Single(recovered.Profiles).Name);
    }

    [Fact]
    public void A_blocked_promotion_keeps_the_previous_recovery_copy_intact()
    {
        var original = SaveProfile();
        var svc = new SettingsService(_path) { WritePatience = TimeSpan.Zero };
        var mine = svc.Load();
        File.Move(_path, _path + ".tmp");
        mine.AutoPopout = true;
        using (new FileStream(_path + ".tmp", FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(svc.Save(mine));

        Assert.False(File.Exists(_path + ".pending"));
        Assert.Equal("Saved", OnlyProfile());
        Assert.Equal(original, File.ReadAllBytes(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_only_whole_profile_survives_a_failed_reset_after_continue(bool reset)
    {
        var original = SaveProfile();
        var closing = new SettingsService(_path);
        var mine = closing.Load();
        var recovery = _path + ".tmp";
        using (new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            Assert.False(closing.Save(mine, wait: true));
            Assert.Equal(original, File.ReadAllBytes(recovery));
            var next = new SettingsService(_path) { StartPatience = TimeSpan.Zero };
            var defaults = next.LoadForStart(() => MessageBoxResult.Continue)!;
            Assert.True(defaults.IsStandIn);
            if (reset) Assert.Null(next.Reset());
            Assert.False(next.Save(defaults, wait: true));
        }

        var left = File.Exists(recovery) ? File.ReadAllBytes(recovery) : null;
        Assert.Equal("Saved", OnlyProfile());
        Assert.Equal(original, left);
        Assert.Equal(original, File.ReadAllBytes(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reset_commits_only_after_the_swap_and_cannot_resurrect_the_old_profile(bool interrupt)
    {
        var original = SaveProfile();
        var recovery = _path + ".tmp";
        File.Move(_path, recovery);
        File.WriteAllText(_path, "{");
        var sawOriginal = false;
        var svc = new SettingsService(_path)
        {
            WritePatience = TimeSpan.Zero,
            BeforeSwap = () =>
            {
                sawOriginal = File.ReadAllBytes(recovery).SequenceEqual(original);
                if (interrupt) throw new IOException("Interrupted before the swap");
            },
        };

        var fresh = svc.Reset();

        Assert.True(sawOriginal);
        if (interrupt)
        {
            Assert.Null(fresh);
            Assert.Equal(original, File.ReadAllBytes(recovery));
            Assert.Equal("Saved", OnlyProfile());
            return;
        }

        Assert.NotNull(fresh);
        Assert.False(File.Exists(recovery));
        Assert.Empty(new SettingsService(_path).Load().Profiles);
        File.Delete(_path);
        Assert.Empty(new SettingsService(_path).Load().Profiles);
        Assert.True(svc.Save(fresh));
        File.WriteAllText(_path, Theirs);
        Assert.False(svc.Save(fresh));
        Assert.Equal(Theirs, File.ReadAllText(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Interruption_on_either_side_of_the_reset_swap_has_one_recovery_outcome(bool committed)
    {
        var original = SaveProfile();
        File.Move(_path, _path + ".previous");
        File.WriteAllText(_path + ".pending", "{}");
        if (committed)
        {
            File.Move(_path + ".pending", _path);
            File.Delete(_path); // even losing the new settings must not resurrect the old ones
        }

        var next = new SettingsService(_path).Load();
        Assert.False(next.IsStandIn);
        if (committed) Assert.Empty(next.Profiles);
        else Assert.Equal(original, File.ReadAllBytes(_path));
    }

    [Fact]
    public void A_held_recovery_file_prevents_reset_before_the_live_file_changes()
    {
        var original = SaveProfile();
        File.WriteAllBytes(_path + ".tmp", original);
        using (new FileStream(_path + ".tmp", FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Null(new SettingsService(_path) { WritePatience = TimeSpan.Zero }.Reset());

        Assert.Equal(original, File.ReadAllBytes(_path));
        Assert.Equal(original, File.ReadAllBytes(_path + ".tmp"));
    }

    [Theory]
    [InlineData(MessageBoxResult.Cancel)]
    [InlineData(MessageBoxResult.Continue)]
    [InlineData(MessageBoxResult.TryAgain)]
    public void Another_damaged_file_after_quarantine_asks_before_trying_again(MessageBoxResult answer)
    {
        File.WriteAllText(_path, "{");
        var moved = 0;
        var asked = 0;
        var svc = new SettingsService(_path)
        {
            AfterQuarantine = () =>
            {
                if (++moved < 5) File.WriteAllText(_path, "[");
            },
        };
        var result = svc.LoadForStart(() =>
        {
            asked++;
            if (answer == MessageBoxResult.TryAgain) File.WriteAllText(_path, Theirs);
            return answer;
        });

        Assert.Equal(1, moved);
        Assert.Equal(1, asked);
        if (answer == MessageBoxResult.TryAgain) Assert.Equal("Theirs", Assert.Single(result!.Profiles).Name);
        else
        {
            if (answer == MessageBoxResult.Cancel) Assert.Null(result);
            else Assert.False(svc.Save(result!));
            Assert.Equal("[", File.ReadAllText(_path));
        }
    }

    [Fact]
    public void A_reset_that_cannot_be_written_says_so_and_keeps_the_file()
    {
        SaveProfile();
        using (Hold())
            Assert.Null(new SettingsService(_path) { WritePatience = TimeSpan.Zero }.Reset());

        Assert.Equal([_path], Directory.GetFiles(_dir));   // no defaults beside it that a later start could take up
        Assert.Equal("Saved", OnlyProfile());
    }

    [Fact]
    public void A_reset_replaces_a_file_that_could_not_be_read()
    {
        SaveProfile();
        var svc = new SettingsService(_path);
        using (Hold()) Assert.True(svc.Load().IsStandIn);

        Assert.True(svc.Save(svc.Reset()!));

        Assert.Empty(new SettingsService(_path).Load().Profiles);
    }

    [Fact]
    public void Sanitize_repairs_out_of_range_values()
    {
        File.WriteAllText(_path,
            "{\"schemaVersion\":0,\"lastUrl\":\"\",\"player\":{\"fadeIdleDelayMs\":777,\"idleWindowOpacity\":5.0,\"constantWindowOpacity\":-0.5,\"lastWidth\":10,\"lastHeight\":10}}");
        var svc = new SettingsService(_path);

        var settings = svc.Load();

        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.Equal("https://www.youtube.com/", settings.LastUrl);
        // No theme block: the junk legacy values seed the theme and repair to safe levels there.
        Assert.Equal(ThemeCatalog.DefaultFadeDelayPreset, settings.Theme.FadeDelayPreset);
        Assert.Equal(1.0, settings.Theme.ActiveWindowOpacity);
        Assert.Equal(1.0, settings.Theme.IdleWindowOpacity);
    }

    [Fact]
    public void Hand_edited_opacity_below_the_ui_floor_is_honored()
    {
        // Spec 7.3 explicit unlock: the Settings sliders stop at 0.45, but a hand-edited
        // settings.json may go down to the 0.10 file floor and Sanitize must NOT repair it.
        File.WriteAllText(_path,
            "{\"player\":{\"idleWindowOpacity\":0.25,\"constantWindowOpacity\":0.10}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        // No theme block: the hand-edited legacy values seed explicit theme overrides, which is
        // what the window actually resolves.
        Assert.Equal(0.25, loaded.Theme.IdleWindowOpacity);
        Assert.Equal(0.10, loaded.Theme.ActiveWindowOpacity);
        Assert.Equal(0.25, ThemePreferenceResolver.IdleWindowOpacity(loaded.Theme));
        Assert.Equal(0.10, ThemePreferenceResolver.ActiveWindowOpacity(loaded.Theme));
    }

    [Fact]
    public void Profiles_and_active_profile_are_sanitized_on_load()
    {
        File.WriteAllText(_path,
            "{\"activeProfileName\":\"Ghost\",\"profiles\":[" +
            "{\"name\":\"   \",\"url\":\"https://www.youtube.com/watch?v=dQw4w9WgXcQ\"}," +
            "{\"name\":\"Legacy\",\"url\":\"https://www.youtube.com/watch?v=dQw4w9WgXcQ\",\"presentation\":\" STANDARD \",\"accentColor\":\"not-a-color\"}," +
            "{\"name\":\"Bogus\",\"url\":\"https://www.youtube.com/watch?v=dQw4w9WgXcQ\",\"presentation\":\"cinema\"}," +
            "{\"name\":\"Keep\",\"url\":\"https://www.youtube.com/watch?v=dQw4w9WgXcQ\",\"presentation\":\"Focused\",\"accentColor\":\"#787878\"}," +
            "{\"name\":\"Blank\",\"url\":\"https://www.youtube.com/watch?v=dQw4w9WgXcQ\",\"presentation\":\"\"}]}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        Assert.Null(loaded.ActiveProfileName);
        Assert.Equal(4, loaded.Profiles.Count);
        Assert.DoesNotContain(loaded.Profiles, p => string.IsNullOrWhiteSpace(p.Name));

        var legacy = loaded.Profiles.Single(p => p.Name == "Legacy");
        Assert.Equal("standard", legacy.Presentation);
        Assert.Null(legacy.AccentColor);

        var bogus = loaded.Profiles.Single(p => p.Name == "Bogus");
        Assert.Null(bogus.Presentation);

        var keep = loaded.Profiles.Single(p => p.Name == "Keep");
        Assert.Equal("focused", keep.Presentation);
        Assert.Equal("#787878", keep.AccentColor);

        var blank = loaded.Profiles.Single(p => p.Name == "Blank");
        Assert.Null(blank.Presentation);
    }

    [Fact]
    public void Reset_recreates_defaults_removes_quarantines_and_preserves_logs_and_webview_data()
    {
        var svc = new SettingsService(_path);
        var populated = new AppSettings { LastUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ" };
        populated.MainWindow.Topmost = true;
        populated.Profiles.Add(new Profile { Name = "Lo-fi", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ" });
        svc.Save(populated);

        // Stale corrupt quarantine file to be cleaned up.
        var corrupt = Path.Combine(_dir, "settings.json.corrupt.20200101-000000.json");
        File.WriteAllText(corrupt, "{}");
        // What a save that was cut off can leave, old settings included.
        var displaced = Path.Combine(_dir, "settings.json~RF31d7a4.TMP");
        File.WriteAllText(displaced, "{}");
        File.WriteAllText(_path + ".tmp", "{}");

        // The sacred invariant: reset never touches the browser session (login) or logs.
        var logsDir = Path.Combine(_dir, "logs");
        var webViewDir = Path.Combine(_dir, "WebView2UserData");
        Directory.CreateDirectory(logsDir);
        Directory.CreateDirectory(webViewDir);
        var logFile = Path.Combine(logsDir, "piplay.log");
        var sessionFile = Path.Combine(webViewDir, "session-cookie");
        File.WriteAllText(logFile, "log line");
        File.WriteAllText(sessionFile, "logged-in");

        var fresh = svc.Reset()!;

        // Returned object is defaults.
        Assert.Equal("https://www.youtube.com/", fresh.LastUrl);
        Assert.Empty(fresh.Profiles);
        Assert.False(fresh.MainWindow.Topmost);

        // On-disk file is defaults too (atomic rewrite, never absent).
        Assert.True(File.Exists(_path));
        var reloaded = svc.Load();
        Assert.Empty(reloaded.Profiles);
        Assert.Equal("https://www.youtube.com/", reloaded.LastUrl);

        // Quarantine cleaned up, sibling logs and WebView2 session preserved.
        Assert.False(File.Exists(corrupt), "Reset should clean up stale quarantines for a clean slate.");
        Assert.Equal([_path], Directory.GetFiles(_dir));
        Assert.True(File.Exists(logFile), "Reset must not delete logs.");
        Assert.True(File.Exists(sessionFile), "Reset must not delete the WebView2 session (login).");
        Assert.Equal("logged-in", File.ReadAllText(sessionFile));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Upgrade_from_schema_3_or_4_unlocks_legacy_fade_and_strip_autohide_locks(int legacySchema)
    {
        File.WriteAllText(_path,
            $"{{\"schemaVersion\":{legacySchema},\"player\":{{\"fadeEnabled\":false,\"stripAutoHide\":false,\"fadeIdleDelayMs\":2500}},\"theme\":{{\"themeId\":\"minimal\",\"stripAutoHide\":false}}}}");
        var svc = new SettingsService(_path);

        var loaded = svc.Load();

        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Null(loaded.Theme.StripAutoHide);
        Assert.True(ThemePreferenceResolver.StripAutoHide(loaded.Theme));
        Assert.Equal(1200, ThemePreferenceResolver.FadeDelayMs(loaded.Theme));
    }

    /// <summary>The effective look a window would paint (accent, fade delay, opacities, auto-hide).</summary>
    private static void AssertEffective(
        AppSettings loaded, string accent, int fadeDelayMs, double active, double idle, bool stripAutoHide)
    {
        Assert.Equal(accent, ThemePreferenceResolver.AccentColor(loaded.Theme));
        Assert.Equal(fadeDelayMs, ThemePreferenceResolver.FadeDelayMs(loaded.Theme));
        Assert.Equal(active, ThemePreferenceResolver.ActiveWindowOpacity(loaded.Theme));
        Assert.Equal(idle, ThemePreferenceResolver.IdleWindowOpacity(loaded.Theme));
        Assert.Equal(stripAutoHide, ThemePreferenceResolver.StripAutoHide(loaded.Theme));
    }
}
