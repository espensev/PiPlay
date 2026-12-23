using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using PiPlay;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// Every ToggleButton must act when <see cref="ToggleButton.IsChecked"/>
/// changes by any path (UI Automation's Toggle pattern sets IsChecked and never raises Click),
/// programmatic seeding must stay side-effect free, and idle opacity must not be coupled to the
/// Fade toggle. Each test drives the control exactly the way the Toggle pattern does.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ToggleStateChangeTests : IDisposable
{
    private static PlayerWindow NewPlayer(
        double constantOpacity = WindowOpacityPolicy.Default,
        double idleOpacity = WindowOpacityPolicy.Default) =>
        new(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540,
            constantWindowOpacity: constantOpacity, idleWindowOpacity: idleOpacity);

    // --- Source Window toggles ---

    [Fact]
    public void Source_pin_toggle_acts_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow(new AppSettings());
        try
        {
            var pin = (ToggleButton)window.FindName("PinToggle")!;
            Assert.False(window.SavedSourceTopmostForTests);   // ctor seeding must not save

            pin.IsChecked = true;
            Assert.True(window.Topmost);
            Assert.True(window.SavedSourceTopmostForTests);    // the state was persisted

            pin.IsChecked = false;
            Assert.False(window.Topmost);
            Assert.False(window.SavedSourceTopmostForTests);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Source_pin_toggle_stays_inert_while_suspended_for_a_popout() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow(new AppSettings
        {
            MainWindow = new WindowSettings { Topmost = true },
        });
        try
        {
            window.SuspendSourcePinForPopoutForTests();
            var pin = (ToggleButton)window.FindName("PinToggle")!;

            pin.IsChecked = true;   // e.g. UI Automation toggling the disabled-looking control
            Assert.False(window.Topmost);
            Assert.True(window.SavedSourceTopmostForTests);   // suspension preference untouched
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Source_auto_toggle_acts_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow(new AppSettings());
        try
        {
            var auto = (ToggleButton)window.FindName("AutoToggle")!;
            Assert.False(window.SavedAutoPopoutForTests);

            auto.IsChecked = true;
            Assert.True(window.SavedAutoPopoutForTests);
            Assert.Contains("(On)", (string)auto.ToolTip);

            auto.IsChecked = false;
            Assert.False(window.SavedAutoPopoutForTests);
            Assert.Contains("(Off)", (string)auto.ToolTip);
        }
        finally
        {
            window.Close();
        }
    });

    // --- Popout Player toggles (M-1) ---

    [Fact]
    public void Popout_pin_toggle_acts_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        try
        {
            var pin = (ToggleButton)w.FindName("PinToggle")!;
            pin.IsChecked = true;
            Assert.True(w.Topmost);
            Assert.Equal("Unpin popout from top", pin.ToolTip);

            pin.IsChecked = false;
            Assert.False(w.Topmost);
            Assert.Equal("Pin popout on top", pin.ToolTip);
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Popout_fade_off_is_session_only_and_writes_nothing_to_the_settings_file() => StaTestThread.Invoke(() =>
    {
        new SettingsService().Save(new AppSettings());
        var main = new MainWindow(new AppSettings());
        var player = NewPlayer();
        main.AttachPlayerForTests(player);
        try
        {
            var settingsFile = AppPaths.SettingsFile;
            var fileBefore = File.ReadAllBytes(settingsFile);

            ((ToggleButton)player.FindName("FadeToggle")!).IsChecked = false;
            Assert.False(player.FadeEnabledForTests);
            main.CompleteReturnForTests();
            Assert.Equal(fileBefore, File.ReadAllBytes(settingsFile));

            // Fade is a choice for this Popout only: nothing in the file could bring it back.
            Assert.False(ContainsFadeEnabled(JsonNode.Parse(File.ReadAllText(settingsFile))!));

            var next = NewPlayer();
            try
            {
                Assert.True(next.FadeEnabledForTests);
                Assert.True(((ToggleButton)next.FindName("FadeToggle")!).IsChecked);
            }
            finally
            {
                next.Close();
            }
        }
        finally
        {
            player.Close();
            main.Close();
        }
    });

    private static bool ContainsFadeEnabled(JsonNode node)
    {
        if (node is JsonObject obj)
            return obj.Any(p => p.Key.Contains("fadeEnabled", StringComparison.OrdinalIgnoreCase)
                || (p.Value is not null && ContainsFadeEnabled(p.Value)));
        return node is JsonArray array && array.Any(item => item is not null && ContainsFadeEnabled(item));
    }

    [Fact]
    public void Popout_fade_toggle_acts_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        try
        {
            var fade = (ToggleButton)w.FindName("FadeToggle")!;
            fade.IsChecked = false;
            Assert.False(w.FadeEnabledForTests);

            fade.IsChecked = true;
            Assert.True(w.FadeEnabledForTests);
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Popout_view_button_asks_and_does_not_turn_by_itself() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        try
        {
            var presentation = (ToggleButton)w.FindName("PresentationToggle")!;
            var turned = 0;
            presentation.Checked += (_, _) => turned++;
            presentation.Unchecked += (_, _) => turned++;
            Assert.Equal(PopoutPresentation.Standard, w.AskedViewForTests);

            PopoutView.Press(w);
            Assert.Equal((PopoutPresentation.Focused, 0), (w.AskedViewForTests, turned));

            PopoutView.Opens(w);
            PopoutView.Press(w);
            Assert.Equal((PopoutPresentation.Standard, 2), (w.AskedViewForTests, turned));
        }
        finally
        {
            w.Close();
        }
    });

    // --- Settings window single-choice groups and switches (M-1) ---

    [Fact]
    public void Settings_tab_toggles_act_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        var appearance = (ToggleButton)w.FindName("AppearanceTabButton")!;
        var stage = (ToggleButton)w.FindName("StageTabButton")!;
        var privacy = (ToggleButton)w.FindName("PrivacyTabButton")!;
        var appearancePanel = (UIElement)w.FindName("AppearanceSectionPanel")!;
        var stagePanel = (UIElement)w.FindName("AdvancedSectionPanel")!;
        var privacyPanel = (UIElement)w.FindName("PrivacySectionPanel")!;

        stage.IsChecked = true;
        Assert.Equal(Visibility.Visible, stagePanel.Visibility);
        Assert.Equal(Visibility.Collapsed, appearancePanel.Visibility);

        privacy.IsChecked = true;
        Assert.Equal(Visibility.Visible, privacyPanel.Visibility);
        Assert.Equal(Visibility.Collapsed, stagePanel.Visibility);

        appearance.IsChecked = true;
        Assert.Equal(Visibility.Visible, appearancePanel.Visibility);
        Assert.Equal(Visibility.Collapsed, privacyPanel.Visibility);
    });

    [Fact]
    public void Settings_theme_card_acts_on_IsChecked_changes_and_seeding_does_not_preview() =>
        StaTestThread.Invoke(() =>
        {
            var previews = 0;
            var w = new SettingsWindow(isBrowserReady: true, themeId: "minimal");
            w.ThemePreviewChanged += () => previews++;

            Assert.Equal("minimal", w.ThemeId);        // seeded selection, no side effects
            Assert.Equal(0, previews);
            Assert.False(w.AppearanceChanged);

            var sharp = (ToggleButton)w.FindName("ThemeSharpDarkPreset")!;
            sharp.IsChecked = true;

            Assert.Equal("sharp-dark", w.ThemeId);
            Assert.Equal(1, previews);
            Assert.True(w.AppearanceChanged);
            Assert.True(sharp.IsChecked);
            Assert.False(((ToggleButton)w.FindName("ThemeMinimalPreset")!).IsChecked);
        });

    [Fact]
    public void Settings_corner_chip_acts_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        var round = (ToggleButton)w.FindName("CornerStyleRoundChip")!;

        round.IsChecked = true;
        Assert.Equal("round", w.CornerStyle);
        Assert.True(w.AppearanceChanged);
        Assert.True(round.IsChecked);
        Assert.False(((ToggleButton)w.FindName("CornerStyleThemeChip")!).IsChecked);
    });

    [Fact]
    public void Settings_fade_delay_chip_acts_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        var longDelay = (ToggleButton)w.FindName("FadeDelayLongPreset")!;

        longDelay.IsChecked = true;
        Assert.Equal("long", w.FadeDelayPreset);
        Assert.True(w.AppearanceChanged);
        Assert.True(longDelay.IsChecked);
        Assert.False(((ToggleButton)w.FindName("FadeDelayShortPreset")!).IsChecked);
    });

    [Fact]
    public void Settings_view_cards_act_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, focusedPresentation: true);
        var standard = (ToggleButton)w.FindName("StandardViewCard")!;
        var focused = (ToggleButton)w.FindName("FocusedViewCard")!;
        Assert.True(focused.IsChecked);
        Assert.False(w.AppearanceChanged);   // ctor seeding must not count as a change
        Assert.True(Grid.GetColumn(standard) < Grid.GetColumn(focused));

        standard.IsChecked = true;
        Assert.False(w.FocusedPresentation);
        Assert.False(focused.IsChecked);
        Assert.True(w.AppearanceChanged);

        focused.IsChecked = true;
        Assert.True(w.FocusedPresentation);
        Assert.False(standard.IsChecked);
    });

    [Fact]
    public void Settings_strip_auto_hide_toggle_acts_on_IsChecked_changes() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, stripAutoHideOverride: false);
        var autoHide = (ToggleButton)w.FindName("StripAutoHideToggle")!;
        Assert.False(w.AppearanceChanged);   // ctor seeding must not count as a change

        autoHide.IsChecked = true;
        Assert.True(w.StripAutoHide);
        Assert.True(w.AppearanceChanged);

        autoHide.IsChecked = false;
        Assert.False(w.StripAutoHide);
    });

    // --- M-4: idle opacity decoupled from Fade ---

    [Fact]
    public void Fade_off_still_eases_the_window_to_the_idle_level() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer(constantOpacity: 1.0, idleOpacity: 0.5);
        try
        {
            var fade = (ToggleButton)w.FindName("FadeToggle")!;
            fade.IsChecked = false;
            Assert.False(w.FadeEnabledForTests);

            // The idle source survives Fade off: the timer stays armed for the opacity dip only.
            Assert.True(w.IsIdleTimerRunningForTests);

            w.TriggerIdleTickForTests();
            Assert.True(w.IsWindowOpacityIdleForTests);

            // Only the strip's own hide stays gated by Fade.
            Assert.False(w.IsChromeStripCollapsedForTests);
            Assert.True(w.IsChromeStripHitTestVisibleForTests);

            w.OnUserActivityForTests();
            Assert.False(w.IsWindowOpacityIdleForTests);
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Selecting_a_profile_keeps_the_session_fade_choice_on_retarget() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        try
        {
            var fade = (ToggleButton)w.FindName("FadeToggle")!;
            fade.IsChecked = false;   // the session's Fade-off choice

            w.RetargetInPlace(
                new YouTubeTarget { VideoId = "abcdefghijk" },
                topmost: true, bounds: null, presentation: PopoutPresentation.Standard);

            Assert.False(w.FadeEnabledForTests);           // session choice survives the retarget
            Assert.True(w.Topmost);                        // pin retarget still applies
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Active_opacity_preview_shows_the_active_level_on_an_idle_popout() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer(constantOpacity: 1.0, idleOpacity: 0.6);
        try
        {
            _ = new WindowInteropHelper(w).EnsureHandle();
            w.EnterWindowOpacityIdleForTests();
            Assert.True(w.IsWindowOpacityIdleForTests);

            // Dragging the "In use" slider must preview the active level.
            w.ApplyWindowOpacity(0.8, 0.6, animate: false);
            Assert.False(w.IsWindowOpacityIdleForTests);

            // Dragging the "When idle" slider keeps previewing at the idle level.
            w.EnterWindowOpacityIdleForTests();
            w.ApplyWindowOpacity(0.8, 0.5, animate: false);
            Assert.True(w.IsWindowOpacityIdleForTests);
        }
        finally
        {
            w.Close();
        }
    });

    // --- M-5: recovery for a browser failure after startup ---

    [Fact]
    public void Browser_process_failure_after_startup_shows_the_recovery_panel() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow();
        try
        {
            window.SetBrowserReadyForTests(true);
            var panel = (UIElement)window.FindName("RuntimeErrorPanel")!;
            var urlBox = (TextBox)window.FindName("UrlBox")!;
            Assert.Equal(Visibility.Collapsed, panel.Visibility);
            Assert.True(urlBox.IsEnabled);

            window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);

            Assert.Equal(Visibility.Visible, panel.Visibility);
            Assert.False(urlBox.IsEnabled);                // source commands disabled
            Assert.Equal(Visibility.Collapsed, ((UIElement)window.FindName("DownloadRuntimeButton")!).Visibility);
        }
        finally
        {
            window.Close();
        }
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { window.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
