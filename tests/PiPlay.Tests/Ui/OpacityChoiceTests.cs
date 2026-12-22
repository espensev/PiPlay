using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>What the two opacity sliders in Settings store, and what they say about each other.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class OpacityChoiceTests : IDisposable
{
    private static (SettingsWindow Window, Slider InUse, Slider Idle, TextBlock Line) Settings(
        string theme = "sharp-dark", double? active = null, double? idle = null)
    {
        var window = new SettingsWindow(isBrowserReady: true, themeId: theme,
            activeOpacityOverride: active, idleOpacityOverride: idle);
        window.SelectSettingsTab("stage");
        return (window, (Slider)window.FindName("ActiveOpacitySlider"), (Slider)window.FindName("IdleOpacitySlider"),
            (TextBlock)window.FindName("IdleOpacityNote"));
    }

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Back_on_the_themes_value_a_slider_follows_the_theme_again(string theme) => StaTestThread.Invoke(() =>
    {
        var preset = ThemeCatalog.PresetFor(theme);
        var (window, inUse, idle, _) = Settings(theme, active: 0.6, idle: 0.5);
        var levels = new List<(double, double)>();
        window.OpacityPreviewChanged += (a, i) => levels.Add((a, i));

        inUse.Value = preset.DefaultActiveWindowOpacity * 100;
        Assert.Equal((null, 0.5), (window.ActiveOpacityOverride, window.IdleOpacityOverride));
        idle.Value = preset.DefaultIdleWindowOpacity * 100;
        Assert.Equal((null, null), (window.ActiveOpacityOverride, window.IdleOpacityOverride));
        Assert.Equal((preset.DefaultActiveWindowOpacity, preset.DefaultIdleWindowOpacity), levels[^1]);
        Assert.True(window.AppearanceChanged);

        // The two are not mixed up, and one step further is a choice again.
        idle.Value -= 1;
        Assert.Null(window.ActiveOpacityOverride);
        Assert.Equal(preset.DefaultIdleWindowOpacity - 0.01, window.IdleOpacityOverride!.Value, 6);
    });

    [Fact]
    public void Idle_above_in_use_says_what_applies() => StaTestThread.Invoke(() =>
    {
        var (window, inUse, idle, line) = Settings();
        void Says(string expected)
        {
            Assert.Equal(expected, line.Text);
            Assert.Equal(expected, AutomationProperties.GetHelpText(idle));
        }

        Says("");                                                // 100% and 100%
        inUse.Value = 80;
        Says("When idle it stays at 80%, never more solid than in use");
        inUse.Value = 70;
        Says("When idle it stays at 70%, never more solid than in use");
        idle.Value = 70;
        Says("");
        idle.Value = 71;
        Says("When idle it stays at 70%, never more solid than in use");
        inUse.Value = 90;
        Says("");
        Assert.Equal(0.71, window.IdleOpacityOverride);          // it only says so; the choice stays
    });

    /// <summary>A value below the sliders' 45%, from a settings file edited by hand, counts as it is.</summary>
    [Fact]
    public void The_line_tells_the_stored_value_below_the_sliders() => StaTestThread.Invoke(() =>
    {
        var (window, inUse, _, line) = Settings(active: 0.2);
        Assert.Equal((45, 0.2), (inUse.Value, window.ActiveOpacityOverride));
        Assert.Equal("When idle it stays at 20%, never more solid than in use", line.Text);
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_line_keeps_its_room_so_the_slider_stays_under_the_pointer(string theme) => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new Models.ThemeSettings { ThemeId = theme });
        var (window, inUse, idle, line) = Settings(theme);
        LiveWindow.Show(window);
        var scroll = (ScrollViewer)window.FindName("SettingsScroll");
        (double, double, double, double) Layout()
        {
            window.UpdateLayout();
            return (idle.TranslatePoint(default, window).Y, idle.ActualWidth, scroll.ExtentHeight, scroll.ScrollableHeight);
        }

        inUse.Value = 100;
        idle.Value = 60;
        Assert.Equal("", line.Text);
        var before = Layout();
        idle.Value = 100;
        inUse.Value = 60;
        Assert.NotEqual("", line.Text);
        Assert.Equal(before, Layout());
        Assert.Equal(0, scroll.ScrollableHeight);                // and all of it fits without scrolling
    });

    [Fact]
    public void A_screen_reader_hears_the_line_once_and_not_with_every_step()
    {
        var (window, line) = StaTestThread.Get(() =>
        {
            var (settings, _, _, note) = Settings();
            LiveWindow.Show(settings);
            return (settings, note);
        });
        using var reader = new ScreenReader(StaTestThread.Get(() => new WindowInteropHelper(window).Handle), line);

        StaTestThread.Invoke(() =>
        {
            for (var level = 99; level > 80; level--) ((Slider)window.FindName("ActiveOpacitySlider")).Value = level;
        });

        reader.HearsOnce("When idle it stays at 8");
    }

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new Models.ThemeSettings());
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
    });
}
