using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using PiPlay;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>
/// The Settings modal as a TRANSACTION: MainWindow.OpenSettings decides between applying and
/// reverting behind the dialog's result, and until these tests nothing drove that decision with a
/// live preview. The real dialog is opened on the shared STA thread with the interaction queued on
/// the dispatcher before the call (the off-screen review tool's trick), so the preview events,
/// the Done/revert decision and the persistence all run the production code paths.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SettingsDialogTransactionTests : IDisposable
{
    [Fact]
    public void Settings_Done_applies_the_previewed_appearance_to_window_popout_and_file() =>
        StaTestThread.Invoke(() =>
        {
            // Persisted baseline: defaults. MainWindow loads this file, Done must write the new one.
            new SettingsService().Save(new AppSettings());
            var w = new MainWindow();
            var player = new PlayerWindow(
                environment: null!,
                url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540);
            w.AttachPlayerForTests(player);
            // WPF refuses an Owner that was never shown; EnsureHandle creates the Win32 window
            // without showing it (the suite's standard trick).
            new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();

            double previewedBackdrop = -1;
            (double Constant, double Idle) previewedPopout = (-1, -1);
            OpenSettingsHidden(w, dialog =>
            {
                // Live preview exactly as a user would build it: preset switch first (it adopts the
                // preset defaults), then the fine-tuning overrides on top.
                ((ToggleButton)dialog.FindName("ThemeSoftGlassPreset")!).IsChecked = true;
                ((AccentColorPicker)dialog.FindName("AccentPicker")!).SelectedColor = "#FF8A65";
                ((Slider)dialog.FindName("AccentIntensitySlider")!).Value = 80;
                ((Slider)dialog.FindName("ActiveOpacitySlider")!).Value = 70;
                ((Slider)dialog.FindName("IdleOpacitySlider")!).Value = 55;
                ((ToggleButton)dialog.FindName("FadeDelayLongPreset")!).IsChecked = true;
                ((ToggleButton)dialog.FindName("CornerStyleSquareChip")!).IsChecked = true;

                // The preview really reached the window and the open Popout before Done was clicked.
                previewedBackdrop = ((Border)w.FindName("MainBarBackdrop")!).Opacity;
                previewedPopout = player.WindowOpacityLevelsForTests;

                ((Button)dialog.FindName("DoneButton")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
            });

            Assert.Equal(0.70, previewedBackdrop);
            Assert.Equal((0.70, 0.55), previewedPopout);

            // The window wears what was previewed.
            Assert.Equal(ThemeColors.ParseColor("#070C14"),
                ((SolidColorBrush)Application.Current.Resources["AppBackground"]).Color);
            Assert.Equal(0.70, ((Border)w.FindName("MainBarBackdrop")!).Opacity);

            // ...so does the open Popout.
            Assert.Equal((0.70, 0.55), player.WindowOpacityLevelsForTests);
            Assert.Equal(TimeSpan.FromMilliseconds(2200), player.FadeIdleDelayForTests);

            // ...and the transaction is persisted, read back from disk rather than in-memory state.
            var persisted = new SettingsService().Load();
            Assert.Equal("soft-glass", persisted.Theme.ThemeId);
            Assert.Equal("#FF8A65", persisted.Theme.AccentColor);
            Assert.Equal(80, persisted.Theme.AccentIntensity);
            Assert.Equal("square", persisted.Theme.CornerStyle);
            Assert.Equal(0.70, persisted.Theme.ActiveWindowOpacity);
            Assert.Equal(0.55, persisted.Theme.IdleWindowOpacity);
            Assert.Equal("long", persisted.Theme.FadeDelayPreset);
            Assert.Equal(2200, ThemePreferenceResolver.FadeDelayMs(persisted.Theme));
        });

    [Theory]
    [InlineData(false)]   // title-bar close and Esc
    [InlineData(true)]    // the Cancel button
    public void Settings_closed_without_Done_reverts_the_preview_and_persists_nothing(bool cancel) =>
        StaTestThread.Invoke(() =>
        {
            new SettingsService().Save(new AppSettings());   // persisted defaults are the baseline
            var w = new MainWindow();
            var player = new PlayerWindow(
                environment: null!,
                url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540);
            w.AttachPlayerForTests(player);
            new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
            var fileBefore = File.ReadAllBytes(AppPaths.SettingsFile);

            double previewedBackdrop = -1;
            (double Constant, double Idle) previewedPopout = (-1, -1);
            OpenSettingsHidden(w, dialog =>
            {
                ((ToggleButton)dialog.FindName("ThemeSoftGlassPreset")!).IsChecked = true;
                ((Slider)dialog.FindName("AccentIntensitySlider")!).Value = 95;
                ((Slider)dialog.FindName("ActiveOpacitySlider")!).Value = 48;

                previewedBackdrop = ((Border)w.FindName("MainBarBackdrop")!).Opacity;
                previewedPopout = player.WindowOpacityLevelsForTests;

                if (cancel)
                    ((Button)dialog.FindName("CancelButton")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                else
                    dialog.Close();
            });

            Assert.Equal(0.48, previewedBackdrop);   // soft-glass live preview, then the 48% override
            Assert.Equal((0.48, 0.72), previewedPopout);

            // Nothing was persisted: the settings file on disk is byte-for-byte unchanged.
            Assert.Equal(fileBefore, File.ReadAllBytes(AppPaths.SettingsFile));

            // The window is back on the persisted appearance.
            Assert.Equal(ThemeColors.ParseColor("#050609"),
                ((SolidColorBrush)Application.Current.Resources["AppBackground"]).Color);
            Assert.Equal(1.0, ((Border)w.FindName("MainBarBackdrop")!).Opacity);
            Assert.Equal(ThemeCatalog.DefaultAccentColor, w.ResolvedAccentColorForTests);
            Assert.Equal(ThemeCatalog.DefaultAccentIntensity, w.EffectiveAccentIntensityForTests);

            // ...and so is the open Popout.
            Assert.Equal((1.0, 1.0), player.WindowOpacityLevelsForTests);
            Assert.Equal(TimeSpan.FromMilliseconds(1200), player.FadeIdleDelayForTests);
        });

    [Theory]
    [InlineData(false)]   // Clear browser data
    [InlineData(true)]    // Reset app state
    public void Settings_closed_by_a_privacy_action_keeps_nothing_that_was_only_tried(bool reset) =>
        StaTestThread.Invoke(() =>
        {
            new SettingsService().Save(new AppSettings());
            var w = new MainWindow();
            new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
            var fileBefore = File.ReadAllBytes(AppPaths.SettingsFile);

            OpenSettingsHidden(w, dialog =>
            {
                ((ToggleButton)dialog.FindName("ThemeSoftGlassPreset")!).IsChecked = true;
                Assert.True(dialog.AppearanceChanged);
                w.BeginBrowserDataClearGatesForTests();   // the action itself does not run here
                // What the button does once its question is answered with yes.
                typeof(SettingsWindow).GetProperty("RequestedAction",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(dialog, reset ? PrivacyAction.ResetAppState : PrivacyAction.ClearBrowserData);
                dialog.DialogResult = true;
            });

            Assert.Equal(fileBefore, File.ReadAllBytes(AppPaths.SettingsFile));
            Assert.Equal(ThemeColors.ParseColor("#050609"),
                ((SolidColorBrush)Application.Current.Resources["AppBackground"]).Color);
            Assert.Equal(1.0, ((Border)w.FindName("MainBarBackdrop")!).Opacity);
        });

    [Fact]
    public void Settings_Done_that_cannot_be_written_says_so_and_is_written_on_close() =>
        StaTestThread.Invoke(() =>
        {
            new SettingsService().Save(new AppSettings());
            var w = new MainWindow();
            new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
            var said = new List<string>();
            w.WarnNotSaved = (_, why) => said.Add(why);

            using (new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                OpenSettingsHidden(w, dialog =>
                {
                    ((ToggleButton)dialog.FindName("ThemeSoftGlassPreset")!).IsChecked = true;
                    ((Button)dialog.FindName("DoneButton")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                });
            }

            Assert.Equal([SettingsService.NotWrittenYet], said);
            Assert.Equal(ThemeColors.ParseColor("#070C14"),
                ((SolidColorBrush)Application.Current.Resources["AppBackground"]).Color);

            w.Close();
            Assert.Equal("soft-glass", new SettingsService().Load().Theme.ThemeId);
        });

    [Fact]
    public void Settings_Done_after_trying_another_theme_keeps_the_saved_adjustments() =>
        StaTestThread.Invoke(() =>
        {
            new SettingsService().Save(new AppSettings
            {
                Theme = new ThemeSettings
                {
                    ThemeId = "sharp-dark", CornerStyle = "round", FadeDelayPreset = "long",
                    StripAutoHide = false, ActiveWindowOpacity = 0.3,
                },
            });
            var w = new MainWindow();
            new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();

            OpenSettingsHidden(w, dialog =>
            {
                ((ToggleButton)dialog.FindName("ThemeSoftGlassPreset")!).IsChecked = true;
                ((ToggleButton)dialog.FindName("ThemeSharpDarkPreset")!).IsChecked = true;
                ((Button)dialog.FindName("DoneButton")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
            });

            var saved = new SettingsService().Load().Theme;
            Assert.Equal("sharp-dark", saved.ThemeId);
            Assert.Equal("round", saved.CornerStyle);
            Assert.Equal("long", saved.FadeDelayPreset);
            Assert.False(saved.StripAutoHide);
            Assert.Equal(0.3, saved.ActiveWindowOpacity);
            Assert.Null(saved.IdleWindowOpacity);
        });

    [Fact]
    public void Trying_another_theme_leaves_inherited_values_inherited_and_carries_a_chosen_accent_back() =>
        StaTestThread.Invoke(() =>
        {
            new SettingsService().Save(new AppSettings { Theme = new ThemeSettings { ThemeId = "sharp-dark" } });
            var w = new MainWindow();
            new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();

            OpenSettingsHidden(w, dialog =>
            {
                ((ToggleButton)dialog.FindName("ThemeSoftGlassPreset")!).IsChecked = true;
                ((AccentColorPicker)dialog.FindName("AccentPicker")!).SelectedColor = "#2DB57F";
                ((ToggleButton)dialog.FindName("ThemeSharpDarkPreset")!).IsChecked = true;
                ((Button)dialog.FindName("DoneButton")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
            });

            var saved = new SettingsService().Load().Theme;
            Assert.Null(saved.StripAutoHide);
            Assert.Null(saved.ActiveWindowOpacity);
            Assert.Null(saved.IdleWindowOpacity);
            // A color chosen by hand belongs to the user, not to the theme it was chosen on.
            Assert.Equal("#2DB57F", saved.AccentColor);
        });

    [Fact]
    public void AccentIntensity_slider_movement_previews_once_per_change_and_never_writes_settings() =>
        StaTestThread.Invoke(() =>
        {
            new SettingsService().Save(new AppSettings());   // a known file to compare against
            var dialog = new SettingsWindow(isBrowserReady: true, themeId: "sharp-dark",
                accentIntensity: 50);
            var previews = new List<int>();
            dialog.AccentIntensityPreviewChanged += previews.Add;
            var fileBefore = File.ReadAllBytes(AppPaths.SettingsFile);

            // Setting Value on the real slider raises ValueChanged through the XAML wiring; each
            // move must produce exactly one preview notification carrying the slider's value.
            ((Slider)dialog.FindName("AccentIntensitySlider")!).Value = 60;
            ((Slider)dialog.FindName("AccentIntensitySlider")!).Value = 75;

            Assert.Equal(new[] { 60, 75 }, previews);
            Assert.Equal(75, dialog.AccentIntensity);
            Assert.Equal("75%", ((TextBlock)dialog.FindName("AccentIntensityValueText")!).Text);
            Assert.True(dialog.AppearanceChanged);
            // Previewing never persists: Done owns the write (pinned end-to-end by the Done test above).
            Assert.Equal(fileBefore, File.ReadAllBytes(AppPaths.SettingsFile));
        });

    /// <summary>
    /// Reset repaints the app past the preview queue. A color picked before it must not arrive late and
    /// paint over the reset, nor be taken for still showing when it is picked again.
    /// </summary>
    [Theory]
    [InlineData(true, ThemeCatalog.DefaultAccentIntensity)]    // the first pick was already on screen
    [InlineData(false, ThemeCatalog.DefaultAccentIntensity)]   // it was still waiting for its preview frame
    [InlineData(true, 80)]                                     // and the same with Intensity moved as well,
    [InlineData(false, 80)]                                    // which repaints the accent on its own
    public void Reset_to_theme_defaults_shows_and_the_same_pick_works_again_after_it(bool painted, int reach) =>
        StaTestThread.Invoke(() =>
        {
            new SettingsService().Save(new AppSettings());
            var w = new MainWindow();
            new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
            const string pick = "#FF8A65";

            (Color, Color) afterReset = default, afterSamePick = default;
            OpenSettingsHidden(w, dialog =>
            {
                void Pick()
                {
                    ((AccentColorPicker)dialog.FindName("AccentPicker")!).SelectedColor = pick;
                    ((Slider)dialog.FindName("AccentIntensitySlider")!).Value = reach;
                }

                Pick();
                if (painted)
                {
                    w.FlushAccentPreviewForTests();
                    Assert.Equal(PaintOf(pick, reach, "sharp-dark"), Painted());
                }

                ((Button)dialog.FindName("ResetPresetDefaultsButton")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                w.FlushAccentPreviewForTests();   // the next preview frame
                afterReset = Painted();

                Pick();
                w.FlushAccentPreviewForTests();
                afterSamePick = Painted();
                dialog.Close();
            });

            Assert.Equal(PaintOf(ThemeCatalog.DefaultAccentColor, ThemeCatalog.DefaultAccentIntensity, "sharp-dark"), afterReset);
            Assert.Equal(PaintOf(pick, reach, "sharp-dark"), afterSamePick);
        });

    /// <summary>
    /// A theme card repaints the app past the preview queue as well, and can bring its own accent.
    /// Intensity repaints the accent in force, which must be the one the dialog shows and Done keeps,
    /// not the one saved before.
    /// </summary>
    [Theory]
    [InlineData(null, null, "#3F84C0")]        // the theme's own accent changes with the card
    [InlineData("#FF8A65", null, "#FF8A65")]   // a picked one stays
    [InlineData(null, "#FF8A65", "#FF8A65")]   // and so does a profile's,
    [InlineData(null, "#2BAED0", "#2BAED0")]   // even where it equals the accent of the theme left behind
    public void Intensity_after_a_theme_card_paints_the_accent_the_dialog_shows(
        string? pickedAccent, string? profileColor, string expected) => StaTestThread.Invoke(() =>
    {
        var settings = new AppSettings();
        if (pickedAccent is not null) settings.Theme.AccentColor = pickedAccent;
        if (profileColor is not null)
        {
            settings.Profiles.Add(new Profile
            {
                Name = "Mixes",
                Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                AccentColor = profileColor,
            });
            settings.ActiveProfileName = "Mixes";
        }
        new SettingsService().Save(settings);
        var w = new MainWindow();
        new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();

        string? dialogShows = null;
        (Color, Color) previewed = default;
        OpenSettingsHidden(w, dialog =>
        {
            ((ToggleButton)dialog.FindName("ThemeMinimalPreset")!).IsChecked = true;
            ((Slider)dialog.FindName("AccentIntensitySlider")!).Value = 80;
            w.FlushAccentPreviewForTests();
            dialogShows = ((AccentColorPicker)dialog.FindName("AccentPicker")!).SelectedColor;
            previewed = Painted();
            ((Button)dialog.FindName("DoneButton")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        });

        Assert.Equal(expected, dialogShows);
        Assert.Equal(PaintOf(expected, 80, "minimal"), previewed);
        Assert.Equal(previewed, Painted());   // Done keeps what was on screen
    });

    // The fill follows the accent alone; the header tint also follows how far it reaches.
    private static (Color Fill, Color Tint) Painted() =>
        (((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color,
         ((SolidColorBrush)Application.Current.Resources["AccentShellTint"]).Color);

    private static (Color Fill, Color Tint) PaintOf(string accent, int intensity, string themeId)
    {
        var set = ThemeColors.DeriveAccentSet(accent, ThemeCatalog.PresetFor(themeId), intensity);
        return (set.Primary, set.ShellTint);
    }

    // The interaction for the dialog about to open. Tests reach this only inside StaTestThread.Invoke,
    // which serializes every WPF test, so one static field is enough.
    private static Action<SettingsWindow>? s_interact;

    /// <summary>
    /// Open the real Settings modal and drive it, without a frame of it reaching the desktop.
    /// OpenSettings constructs the dialog and shows it in one call, so the dialog is hidden through
    /// an implicit style: its setters apply while the dialog initializes, before ShowDialog runs, and
    /// no frame can exist before that. (Opacity 0 and ShowActivated false is also how
    /// SettingsWindowAppearanceTests shows this dialog without showing it.)
    /// Measured on this suite, nothing applied later works: the Loaded event fires after two render
    /// passes, a callback queued at the dispatcher's highest priority before the modal opens runs
    /// after three, a timer shows the dialog for its interval, and WPF clamps a CenterOwner dialog
    /// back onto the nearest monitor.
    /// </summary>
    private static void OpenSettingsHidden(Window owner, Action<SettingsWindow> interact)
    {
        s_interact = interact;
        var resources = Application.Current.Resources;
        var previous = resources[typeof(SettingsWindow)];
        resources[typeof(SettingsWindow)] = new Style(typeof(SettingsWindow))
        {
            Setters =
            {
                new Setter(Window.OpacityProperty, 0.0),          // nothing painted
                new Setter(Window.ShowActivatedProperty, false),  // and it takes no focus
            },
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1) };
        timer.Tick += (_, _) =>
        {
            var dialog = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(d => d.IsVisible);
            if (dialog is null) return;   // not shown yet; the next tick looks again
            timer.Stop();
            // Hidden before it was ever shown. Fail rather than put a window on the owner's desktop.
            Assert.Equal(0, dialog.Opacity);
            var pending = s_interact;
            s_interact = null;
            pending?.Invoke(dialog);
        };
        timer.Start();
        try
        {
            ((MainWindow)owner).OpenSettingsForTests(owner);
        }
        finally
        {
            timer.Stop();
            resources.Remove(typeof(SettingsWindow));
            if (previous is not null) resources[typeof(SettingsWindow)] = previous;
            s_interact = null;
        }
    }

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
