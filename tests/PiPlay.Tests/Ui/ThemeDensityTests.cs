using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests.Ui;

/// <summary>
/// The Source and Settings follow the density of the theme. The Popout has one size in every theme and takes the rest
/// of the theme (docs/Theme_Preset_Differences.md).
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ThemeDensityTests : IDisposable
{
    // The first display scale a process asks for is the one of all its windows that are not on a screen. It has to be
    // the process's own, or the scales below would stay for the tests after them.
    static ThemeDensityTests() => StaTestThread.Invoke(() =>
        VisualTreeHelper.SetRootDpi(new Border(), VisualTreeHelper.GetDpi(new Border())));

    private static ThemePreset Use(string themeId)
    {
        var preset = ThemeCatalog.PresetFor(themeId);
        ThemeResourceApplier.Apply(Application.Current.Resources,
            new ThemeSettings { ThemeId = themeId, AccentColor = preset.DefaultAccentColor });
        return preset;
    }

    // Up to a pixel at any display scale. At 150 % a line of text is that much higher, and so is its button.
    private static void High(double expected, FrameworkElement element, string where = "") =>
        Assert.True(Math.Abs(expected - element.ActualHeight) < 1,
            $"{element.Name} {where}: {element.ActualHeight:0.##} high, the theme says {expected}.");

    private static T Named<T>(Window w, string name) where T : FrameworkElement => (T)w.FindName(name);

    private static Color Of(Brush? brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    // The window's content, laid out without ever showing the window.
    private static FrameworkElement Lay(Window w, double width, double height)
    {
        var content = (FrameworkElement)w.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        return content;
    }

    private static PlayerWindow Popout()
    {
        var player = new PlayerWindow(null!, "https://www.youtube.com/watch?v=dQw4w9WgXcQ", false, null, 960, 540);
        player.SetStageTitle("BEST OF 1990s UK GARAGE: two hours of old school classics, remastered and mixed");
        return player;
    }

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_Popout_keeps_its_size_in_every_theme_and_wears_the_rest_of_it(string themeId) =>
        StaTestThread.Invoke(() =>
        {
            var preset = Use(themeId);
            var player = Popout();
            Assert.Equal((320.0, 180.0), (player.MinWidth, player.MinHeight));

            foreach (var width in new[] { player.MinWidth, 960 })
            {
                Lay(player, width, player.MinHeight);
                var strip = Named<Border>(player, "ChromeStrip");
                High(38, strip);
                var buttons = UiInput.Descendants<ButtonBase>(strip).Where(b => b.Visibility == Visibility.Visible).ToList();
                Assert.Equal(width == 960 ? 7 : 4, buttons.Count);
                foreach (var button in buttons)
                {
                    High(30, button);
                    Assert.Equal(30, button.ActualWidth, 0.9);
                    var plate = UiInput.Descendants<Border>(button).First();
                    Assert.Equal(new CornerRadius(preset.Radii.IconButton), plate.CornerRadius);
                }
                // All of them are inside the window and the title still has room.
                Assert.True(buttons.Max(b => b.TranslatePoint(new Point(30, 0), strip).X) <= width - 12);
                Assert.True(Named<TextBlock>(player, "PopoutTitleText").ActualWidth >= 80);
            }

            var hover = ThemeColors.ParseColor(preset.Palette.SurfaceHover);
            Assert.Equal(hover, Of((Brush)Named<Button>(player, "SettingsButton").FindResource("SurfaceHover")));
            Assert.Equal(ThemeColors.ParseColor(preset.Palette.TextSecondary),
                Of(Named<TextBlock>(player, "PopoutTitleText").Foreground));
            Assert.Equal(ThemeColors.DeriveAccentSet(preset.DefaultAccentColor, preset, 50).PopoutEdge,
                Of(Named<Border>(player, "PopoutEdgeBorder").BorderBrush));
        });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_controls_of_the_Source_follow_the_theme_at_its_smallest_size(string themeId) =>
        StaTestThread.Invoke(() =>
        {
            var density = Use(themeId).Density;
            var main = new MainWindow(new AppSettings());
            Assert.Equal((760.0, 480.0), (main.MinWidth, main.MinHeight));
            main.ShowSourceNotice(MainWindow.ProfileDidNotPopOut);
            foreach (var width in new[] { main.MinWidth, 1180 })
            {
                main.ApplySourceToolbarLayout(width);
                var content = Lay(main, width, main.MinHeight);
                foreach (var name in new[] { "UrlBox", "PopOutButton", "SourceNoticeCloseButton" })
                    High(density.ControlHeight, Named<Control>(main, name), $"at {width}");
                foreach (var name in new[] { "ProfilesButton", "PinToggle", "AutoToggle", "SettingsButton", "CloseButton" })
                    High(density.IconButtonSize, Named<Control>(main, name), $"at {width}");
                // The title bar keeps its height: Windows drags the window by it.
                High(52, Named<Grid>(main, "TitleBar"));
                var close = Named<Button>(main, "CloseButton");
                Assert.Equal(width - 12, close.TranslatePoint(new Point(close.ActualWidth, 0), content).X, 1.0);
            }
        });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_buttons_that_wait_for_a_problem_follow_the_theme(string themeId) => StaTestThread.Invoke(() =>
    {
        var control = Use(themeId).Density.ControlHeight;
        var main = new MainWindow(new AppSettings());
        var panel = Named<FrameworkElement>(main, "RuntimeErrorPanel");
        panel.Visibility = Visibility.Visible;
        Lay(main, 760, 480);
        var buttons = UiInput.Descendants<Button>(panel).ToList();
        Assert.Equal(2, buttons.Count);
        Assert.All(buttons, b => High(control, b));
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_controls_of_Settings_follow_the_theme(string themeId) => StaTestThread.Invoke(() =>
    {
        var control = Use(themeId).Density.ControlHeight;
        var dialog = new SettingsWindow(isBrowserReady: true, themeId: themeId);
        foreach (var (tab, onlyHere) in new (string, string[])[]
                 {
                     ("appearance", ["CornerStyleThemeChip", "ResetPresetDefaultsButton"]),
                     ("stage", ["FadeDelayShortPreset", "ResetPresetDefaultsButton"]),
                     ("privacy", ["ResetAppStateButton", "ClearBrowserDataButton"]),
                 })
        {
            dialog.SelectSettingsTab(tab);
            Lay(dialog, 540, 720);
            foreach (var name in (string[])
                     ["AppearanceTabButton", "StageTabButton", "PrivacyTabButton", "DoneButton", "CancelButton", .. onlyHere])
                High(control, Named<Control>(dialog, name), $"on {tab}");
        }
    });

    // A line of 1 DIP is one and a half pixels at 150 %. It is drawn as whole pixels only when the element that draws
    // it is measured in whole pixels. The windows themselves may not be: that clips their text.
    [Theory]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.5)]
    public void The_lines_of_the_windows_are_sharp_at_every_display_scale(double scale) => StaTestThread.Invoke(() =>
    {
        Use("sharp-dark");
        var main = new MainWindow(new AppSettings());
        main.ShowSourceNotice(MainWindow.ProfileDidNotPopOut);
        AssertSharp("title bar and notice", main, 760, 480, new Point(3, 3), 107, colors: 5);
        AssertSharp("Popout", Popout(), 320, 180, new Point(8, 3), 57, colors: 3);
        AssertSharp("head of Settings", new SettingsWindow(isBrowserReady: true), 540, 720, new Point(8, 3), 97, colors: 3);
        AssertSharp("foot of Settings", new SettingsWindow(isBrowserReady: true), 540, 720, new Point(8, 620), 97, colors: 3);

        void AssertSharp(string what, Window w, double width, double height, Point from, double length, int colors)
        {
            var content = (FrameworkElement)w.Content;
            w.Content = null;
            var host = new Border { Child = content, Background = Brushes.Black };
            VisualTreeHelper.SetRootDpi(host, new DpiScale(scale, scale));
            host.Measure(new Size(width, height));
            host.Arrange(new Rect(0, 0, width, height));
            host.UpdateLayout();
            var picture = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            picture.Render(host);
            var pixels = new int[(int)(length * scale)];
            picture.CopyPixels(new Int32Rect((int)(from.X * scale), (int)(from.Y * scale), 1, pixels.Length), pixels, 4, 0);
            var seen = 1 + Enumerable.Range(1, pixels.Length - 1).Count(i => pixels[i] != pixels[i - 1]);
            Assert.True(seen == colors, $"{what}: {seen} colors along a line where {colors} are drawn.");
        }
    });

    public void Dispose() => StaTestThread.Invoke(() =>
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings()));
}
