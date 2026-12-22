using System.Windows;
using System.Windows.Media;
using PiPlay;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Wpf)]
public class MainWindowProfileAccentTests : IDisposable
{
    // Selecting a profile RE-TINTS the app. These tests previously pinned the opposite
    // (the v0.6.0 split); the reversal is the point of the change.

    [Fact]
    public void Profile_selection_repaints_accent_and_shell_resources_P2() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.ReplaceSettingsForTests(SettingsWithProfiles());
        var preset = ThemeCatalog.PresetFor("sharp-dark");

        w.SelectProfileForTests("Violet");
        Assert.Equal("#A78BFA", w.ResolvedAccentColorForTests);
        var violet = ThemeColors.DeriveAccentSet("#A78BFA", preset);
        Assert.Equal(violet.Primary, ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color);
        Assert.Equal(violet.ShellTint, ((SolidColorBrush)Application.Current.Resources["AccentShellTint"]).Color);

        // Switching to a colorless profile must repaint back to the GLOBAL accent, not leave violet stuck.
        w.SelectProfileForTests("Plain");
        Assert.Equal("#00D4FF", w.ResolvedAccentColorForTests);
        var global = ThemeColors.DeriveAccentSet("#00D4FF", preset);
        Assert.Equal(global.Primary, ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color);
        Assert.Equal(global.ShellTint, ((SolidColorBrush)Application.Current.Resources["AccentShellTint"]).Color);

        // The two presentations must actually be DIFFERENT, or "re-tints the app" is a lie.
        Assert.NotEqual(violet.Primary, global.Primary);
    });

    [Fact]
    public void A_very_dark_profile_color_still_paints_a_visible_accent_but_stores_exactly() =>
        StaTestThread.Invoke(() =>
        {
            var settings = SettingsWithProfiles();
            settings.Profiles.Single(p => p.Name == "Violet").AccentColor = "#0B0E11";
            var w = new MainWindow();
            w.ReplaceSettingsForTests(settings);
            var preset = ThemeCatalog.PresetFor("sharp-dark");

            w.SelectProfileForTests("Violet");

            // Resolved value stays EXACT...
            Assert.Equal("#0B0E11", w.ResolvedAccentColorForTests);

            // ...while the PAINTED accent is lifted enough to remain visible on the chrome surface,
            // otherwise a dark profile would render the toolbar glyphs invisible.
            var painted = ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color;
            var surfaceHover = ThemeColors.ParseColor(preset.Palette.SurfaceHover);
            Assert.True(ThemeColors.ContrastRatio(painted, surfaceHover) >= 3.0,
                $"Dark profile accent paints at only {ThemeColors.ContrastRatio(painted, surfaceHover):F2}:1.");
        });

    [Fact]
    public void Settings_is_told_about_the_color_it_edits_only_when_that_is_a_profiles() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.ReplaceSettingsForTests(SettingsWithProfiles());
        Assert.Null(w.AccentEditContext);

        w.SelectProfileForTests("Violet");
        Assert.Contains("“Violet”", w.AccentEditContext);

        w.SelectProfileForTests("Plain");   // has no color, so the app accent is showing
        Assert.Null(w.AccentEditContext);
    });

    [Fact]
    public void Settings_done_preserves_the_global_fallback_and_repaints_the_profile_accent() =>
        StaTestThread.Invoke(() =>
        {
            var settings = SettingsWithProfiles();
            var w = new MainWindow();
            w.ReplaceSettingsForTests(settings);
            w.SelectProfileForTests("Violet");

            // Drive the exact post-dialog contract without showing a modal window. The dialog carries
            // the effective/profile accent even when only another Appearance control was touched.
            w.ApplyPlayerPreferences(
                "minimal", "#A78BFA", "normal", true,
                null, null, null, "round", 75);

            Assert.Equal("#00D4FF", settings.Theme.AccentColor);
            Assert.Equal("#A78BFA", settings.Profiles.Single(p => p.Name == "Violet").AccentColor);
            Assert.True(settings.Player.FocusedPresentation);

            var expected = ThemeColors.DeriveAccentSet(
                "#A78BFA", ThemeCatalog.PresetFor("minimal"), accentIntensity: 75);
            Assert.Equal(expected.Primary,
                ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color);
            Assert.Equal(expected.ChromeGlyph,
                ((SolidColorBrush)Application.Current.Resources["AccentChromeGlyph"]).Color);
            Assert.Equal(expected.ShellTint,
                ((SolidColorBrush)Application.Current.Resources["AccentShellTint"]).Color);

            // The preserved global remains observable after the profile stops overriding it.
            w.SelectProfileForTests(null);
            Assert.Equal("#00D4FF", w.ResolvedAccentColorForTests);
        });

    [Fact]
    public void Selecting_a_profile_keeps_the_Source_pin_independent_of_the_profile_pin() =>
        StaTestThread.Invoke(() =>
        {
            var settings = SettingsWithProfiles();
            settings.MainWindow.Topmost = false;
            settings.Profiles.Single(p => p.Name == "Violet").Topmost = true;
            var w = new MainWindow();
            w.ReplaceSettingsForTests(settings);

            w.SelectProfileForTests("Violet");
            Assert.Equal("Violet", settings.ActiveProfileName);
            Assert.Equal("#A78BFA", w.ResolvedAccentColorForTests);
            Assert.False(w.Topmost);   // the profile pin governs Popout launches only

            // A profile pin of null must not un-pin a pinned Source window either.
            settings.MainWindow.Topmost = true;
            w.SelectProfileForTests(null);
            Assert.Null(settings.ActiveProfileName);
            Assert.Equal("#00D4FF", w.ResolvedAccentColorForTests);
            Assert.True(w.Topmost);
        });

    private static AppSettings SettingsWithProfiles() => new()
    {
        Theme = new ThemeSettings { AccentColor = "#00D4FF" },
        Profiles =
        {
            new Profile { Name = "Violet", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", AccentColor = "#A78BFA" },
            new Profile { Name = "Plain", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ" },
        },
    };

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings());
        new SettingsService().Save(new AppSettings());
        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { w.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
