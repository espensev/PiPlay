using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests.Ui;

/// <summary>
/// Where the upper half of the accent intensity shows in the real windows. What the colors are, and that everything on
/// them stays readable, is in <c>AccentIntensityTests</c>.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class AccentReachTests : IDisposable
{
    private const string Accent = "#4A1230";

    private static DerivedAccentSet Use(string themeId, int intensity, string accent = Accent)
    {
        ThemeResourceApplier.Apply(Application.Current.Resources,
            new ThemeSettings { ThemeId = themeId, AccentColor = accent, AccentIntensity = intensity });
        return ThemeColors.DeriveAccentSet(accent, ThemeCatalog.PresetFor(themeId), intensity);
    }

    private static MainWindow Source() => new(new AppSettings());

    private static PlayerWindow Popout() =>
        new(null!, "https://www.youtube.com/watch?v=dQw4w9WgXcQ", false, null, 960, 540);

    private static T Named<T>(Window w, string name) where T : FrameworkElement => (T)w.FindName(name);

    private static Color Of(Brush? brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    private static Color Resource(FrameworkElement at, string key) => Of((Brush)at.FindResource(key));

    // The window's content, laid out without ever showing the window.
    private static FrameworkElement Lay(Window w, double width, double height)
    {
        var content = (FrameworkElement)w.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        return content;
    }

    // Only WPF's own mouse can say that it is over something.
    private static void Hover(UIElement over) => over.SetValue((DependencyPropertyKey)typeof(UIElement)
        .GetField("IsMouseOverPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!, true);

    private static T Part<T>(Control of, string name) => Assert.IsType<T>(of.Template.FindName(name, of));

    private static Color[] Stops(Brush? brush) =>
        [.. Assert.IsType<LinearGradientBrush>(brush).GradientStops.OrderBy(s => s.Offset).Select(s => s.Color)];

    // The dial goes back and forth on windows that are open, so each place has to follow and none may stick.
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_accent_reaches_the_title_bar_the_notice_the_card_and_the_controls_on_them(string themeId) =>
        StaTestThread.Invoke(() =>
        {
            Use(themeId, 50);
            var main = Source();
            foreach (var intensity in new[] { 50, 100, 75, 0 })
            {
                var s = Use(themeId, intensity);
                var bar = Named<Border>(main, "MainBarBackdrop");
                Assert.Equal([s.ShellTint, s.ShellBase], Stops(bar.Background));
                Assert.Equal(s.BackgroundWash, Of(main.Background));
                foreach (var name in new[] { "SourceNotice", "PlaceholderCard" })
                    Assert.Equal(s.ShellBase, Of(Named<Border>(main, name).Background));
                foreach (var name in new[] { "MainBarBackdrop", "SourceNotice", "PlaceholderCard" })
                    Assert.Equal(s.ShellEdge, Of(Named<Border>(main, name).BorderBrush));
                Assert.Equal(s.ShellText, Of(Named<TextBlock>(main, "ChannelTag").Foreground));

                foreach (var name in new[] { "UrlBox", "PinToggle", "PopOutButton", "SettingsButton", "PlaceholderShowPopoutButton" })
                {
                    Assert.Equal(s.ShellRaised, Resource(Named<Control>(main, name), "SurfaceRaised"));
                    Assert.Equal(s.ShellHover, Resource(Named<Control>(main, name), "SurfaceHover"));
                }
                Assert.Equal(s.ShellRaised, Of(Named<TextBox>(main, "UrlBox").Background));

                // These two stand on the theme's own surfaces.
                var own = ThemeCatalog.PresetFor(themeId).Palette;
                foreach (var name in new[] { "ProfilePanel", "RuntimeErrorPanel" })
                {
                    var panel = Named<FrameworkElement>(main, name);
                    Assert.Equal(ThemeColors.ParseColor(own.SurfaceRaised), Resource(panel, "SurfaceRaised"));
                    Assert.Equal(ThemeColors.ParseColor(own.SurfaceHover), Resource(panel, "SurfaceHover"));
                }
            }
        });

    // Near 60 their fill has the brightness of the surface below it, and only the line shows their shape.
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Every_field_and_button_on_a_tint_has_a_line_around_it(string themeId) => StaTestThread.Invoke(() =>
    {
        Use(themeId, 60);
        var main = Source();
        main.ShowSourceNotice(MainWindow.ProfileDidNotPopOut);
        foreach (var name in new[] { "SourcePlaceholder", "RuntimeErrorPanel" })
            Named<FrameworkElement>(main, name).Visibility = Visibility.Visible;
        Named<ToggleButton>(main, "PinToggle").IsChecked = Named<ToggleButton>(main, "AutoToggle").IsChecked = true;
        Lay(main, 1180, 760);
        Border? Shape(Control c) => c.Template?.FindName("bd", c) as Border;

        List<Control> raised = [];
        foreach (var intensity in new[] { 60, 75, 100 })
        {
            var s = Use(themeId, intensity);
            // Off without a browser, the main buttons take this fill too. They have a stronger line then.
            raised = UiInput.Descendants<Control>((Visual)main.Content)
                .Where(c => Shape(c)?.Background is SolidColorBrush fill && fill.Color == s.ShellRaised)
                .Where(c => c.Name is not ("PopOutButton" or "PlaceholderBringBackButton")).ToList();
            Assert.Equal(["AutoToggle", "PinToggle", "PlaceholderSaveProfileButton", "PlaceholderShowPopoutButton",
                "ProfilesButton", "SourceNoticeCloseButton", "UrlBox"], raised.Select(c => c.Name).Order(StringComparer.Ordinal));
            Assert.All(raised, c => Assert.Equal(s.ShellOutline, Of(Shape(c)!.BorderBrush)));
        }

        // Still at 100. The panel that asks for WebView2 is not tinted.
        var retry = UiInput.Descendants<Button>(Named<Border>(main, "RuntimeErrorPanel")).Single(b => b.Content is "Retry");
        Assert.Equal(0, Of(Shape(retry)!.BorderBrush).A);

        Use(themeId, 50);
        Assert.All(raised, c => Assert.Equal(0, Of(Shape(c)!.BorderBrush).A));
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_accent_reaches_the_bar_of_the_Popout_and_leaves_the_video_alone(string themeId) =>
        StaTestThread.Invoke(() =>
        {
            Use(themeId, 50);
            var player = Popout();
            foreach (var intensity in new[] { 50, 100, 75, 0 })
            {
                var s = Use(themeId, intensity);
                var strip = Named<Border>(player, "ChromeStrip");
                Assert.Equal([s.PopoutHudTint, s.PopoutHudBackground], Stops(strip.Background));

                // What touches the video: the line below the bar, the edge of the window and the window behind it, near
                // black. Nothing lies over it.
                Assert.Equal(ThemeColors.ParseColor(ThemeCatalog.PresetFor(themeId).Palette.BorderSubtle), Of(strip.BorderBrush));
                Assert.Equal(s.PopoutEdge, Of(Named<Border>(player, "PopoutEdgeBorder").BorderBrush));
                Assert.Equal(s.Letterbox, Of(player.Background));
                var video = Named<FrameworkElement>(player, "Player");
                Assert.Equal(1.0, video.Opacity);
                Assert.All(((Panel)video.Parent).Children.Cast<FrameworkElement>().Where(e => e != video),
                    e => Assert.NotEqual(Grid.GetRow(video), Grid.GetRow(e)));
            }
        });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void A_hovered_button_takes_the_accent_with_all_that_is_on_it(string themeId) => StaTestThread.Invoke(() =>
    {
        Use(themeId, 50);
        var (main, player) = (Source(), Popout());
        var (profiles, eye) = (Named<Button>(main, "ProfilesButton"), Named<ToggleButton>(player, "FadeToggle"));
        eye.IsChecked = false;   // marked with the accent, and still is when hovered
        Control[] hovered =
        [
            profiles, Named<Button>(main, "SaveProfileButton"), Named<ToggleButton>(main, "PinToggle"),
            eye, Named<Button>(player, "SettingsButton"), Named<ToggleButton>(player, "PinToggle"),
        ];
        Lay(main, 1180, 760);
        Lay(player, 960, 540);
        foreach (var button in hovered) Hover(button);

        foreach (var intensity in new[] { 50, 100, 75, 0 })
        {
            var s = Use(themeId, intensity);
            Assert.All(hovered, b => Assert.Equal(s.ShellHover, Of(Part<Border>(b, "bd").Background)));
            Assert.Equal(s.ShellMark, Of(Named<Rectangle>(main, "ProfilesButtonRail").Fill));
            Assert.Equal(s.ShellText, Of(Named<TextBlock>(main, "ProfilesButtonText").Foreground));
            Assert.Equal(s.ShellMark, Of(Part<LineIcon>(eye, "icon").Foreground));
            // While its panel is open.
            profiles.Tag = "Open";
            Assert.Equal(s.ShellMark, Of(Part<Border>(profiles, "bd").BorderBrush));
            profiles.Tag = null;
        }
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Disabled_labels_remain_readable_on_the_title_bar_and_card(string themeId) => StaTestThread.Invoke(() =>
    {
        Use(themeId, 50);
        var main = Source();
        var profiles = Named<Button>(main, "ProfilesButton");
        var save = Named<Button>(main, "PlaceholderSaveProfileButton");
        profiles.IsEnabled = save.IsEnabled = false;
        Lay(main, 1180, 760);
        save.ApplyTemplate();

        foreach (var intensity in new[] { 0, 25, 50, 75, 100 })
        foreach (var accent in new[] { "#FF0000", "#FFFFFF", "#000000" })
        {
            Use(themeId, intensity, accent);
            foreach (var button in new[] { profiles, save })
            {
                var text = button == profiles ? Named<TextBlock>(main, "ProfilesButtonText").Foreground : button.Foreground;
                var body = Part<Border>(button, "bd");
                var ratio = ThemeColors.ContrastRatio(Of(text), Of(body.Background));
                Assert.True(button.Opacity == 1 && body.Opacity == 1 && ratio >= 4.5,
                    $"{button.Name} at {intensity} has opacity {button.Opacity * body.Opacity} and label contrast {ratio}");
            }
        }
    });

    // The bar is lighter there than at its end. AccentIntensityTests asks for the contrast of the button's fill at this place.
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_main_button_stands_where_the_wash_of_the_title_bar_has_nearly_ended(string themeId) =>
        StaTestThread.Invoke(() =>
        {
            Use(themeId, 100);
            var main = Source();
            var end = ((LinearGradientBrush)Named<Border>(main, "MainBarBackdrop").Background).GradientStops.Max(s => s.Offset);
            for (var width = main.MinWidth; width <= 1400; width += 20)
            {
                main.ApplySourceToolbarLayout(width);
                var start = Named<Button>(main, "PopOutButton").TranslatePoint(new Point(), Lay(main, width, 480)).X;
                Assert.True(start / width / end >= Theme.AccentIntensityTests.MainButtonStart,
                    $"At {width} the button starts at {start / width / end:0.000} of the gradient.");
            }
        });

    [Fact]
    public void The_bar_of_the_Popout_has_one_color_under_all_its_buttons() => StaTestThread.Invoke(() =>
    {
        foreach (var width in new[] { 320.0, 380, 400, 440, 460, 960 })
        {
            var player = Popout();
            Lay(player, width, 180);
            var strip = Named<Border>(player, "ChromeStrip");
            var end = ((LinearGradientBrush)strip.Background).GradientStops.Max(s => s.Offset) * strip.ActualWidth;
            var first = UiInput.Descendants<ButtonBase>(strip).Where(b => b.Visibility == Visibility.Visible)
                .Min(b => b.TranslatePoint(new Point(), strip).X);
            Assert.True(end <= first, $"At {width} the color changes until {end:0}, the first button starts at {first:0}.");
        }
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Settings_wears_the_accent_and_shows_it_while_the_dial_moves(string themeId) => StaTestThread.Invoke(() =>
    {
        Use(themeId, 50);
        var main = new MainWindow(new AppSettings
        {
            Theme = new ThemeSettings { ThemeId = themeId, AccentColor = Accent, AccentIntensity = 50 },
        });
        var player = Popout();
        main.AttachPlayerForTests(player);
        var dialog = new SettingsWindow(isBrowserReady: true, themeId: themeId, accentColor: Accent, accentIntensity: 50);
        dialog.AccentIntensityPreviewChanged += main.QueueAccentIntensityPreviewForTests;
        var parts = ((Panel)((Border)dialog.Content).Child).Children.OfType<Border>().ToList();
        var (head, foot) = (parts.Single(b => Grid.GetRow(b) == 0), parts.Single(b => Grid.GetRow(b) == 2));

        foreach (var intensity in new[] { 100, 75, 50 })
        {
            Named<Slider>(dialog, "AccentIntensitySlider").Value = intensity;
            main.FlushAccentPreviewForTests();   // the timer's work
            var s = ThemeColors.DeriveAccentSet(Accent, ThemeCatalog.PresetFor(themeId), intensity);
            Assert.Equal(s.ShellBase, Of(head.Background));
            Assert.Equal(s.ShellEdge, Of(head.BorderBrush));
            Assert.Equal(s.ShellEdge, Of(foot.BorderBrush));
            Assert.Equal([s.ShellTint, s.ShellBase], Stops(Named<Border>(main, "MainBarBackdrop").Background));
            Assert.Equal([s.PopoutHudTint, s.PopoutHudBackground], Stops(Named<Border>(player, "ChromeStrip").Background));
        }
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_line_before_Settings_can_be_seen_on_every_tint(string themeId) => StaTestThread.Invoke(() =>
    {
        Use(themeId, 50);
        var line = Named<Border>(Source(), "CaptionDivider");
        foreach (var accent in new[] { Accent, "#FFFFFF", "#000000", "#FF0000", "#00FF00", "#0000FF", "#FFFF00" })
            foreach (var intensity in new[] { 0, 50, 75, 100 })
            {
                var s = Use(themeId, intensity, accent);
                var color = Of(line.Background);
                foreach (var bar in new[] { s.ShellBase, s.ShellTint })
                {
                    var seen = ThemeColors.CompositeOver(
                        Color.FromArgb((byte)Math.Round(255 * line.Opacity), color.R, color.G, color.B), bar);
                    var ratio = ThemeColors.ContrastRatio(seen, bar);
                    Assert.True(ratio >= 1.8, $"{accent} @{intensity}: {ratio:0.00}:1");
                }
            }
    });

    public void Dispose() => StaTestThread.Invoke(() =>
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings()));
}
