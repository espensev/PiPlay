using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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

                // The colored bars of the profiles need the theme's hover color under them.
                var own = ThemeColors.ParseColor(ThemeCatalog.PresetFor(themeId).Palette.SurfaceHover);
                Assert.Equal(own, Resource(Named<Button>(main, "ProfilesButton"), "SurfaceHover"));
                Assert.Equal(own, Resource(Named<ProfilePanel>(main, "ProfilePanel"), "SurfaceHover"));
            }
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
                Assert.Equal([strip, video], ((Panel)video.Parent).Children.Cast<FrameworkElement>());
            }
        });

    [Fact]
    public void The_bar_of_the_Popout_has_one_color_under_all_its_buttons() => StaTestThread.Invoke(() =>
    {
        foreach (var width in new[] { 320.0, 380, 400, 440, 460, 960 })
        {
            var player = Popout();
            var content = (FrameworkElement)player.Content;
            content.Measure(new Size(width, 180));
            content.Arrange(new Rect(0, 0, width, 180));
            content.UpdateLayout();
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
        var head = ((Panel)((Border)dialog.Content).Child).Children.OfType<Border>().First(b => Grid.GetRow(b) == 0);

        foreach (var intensity in new[] { 100, 75, 50 })
        {
            Named<Slider>(dialog, "AccentIntensitySlider").Value = intensity;
            main.FlushAccentPreviewForTests();   // the timer's work
            var s = ThemeColors.DeriveAccentSet(Accent, ThemeCatalog.PresetFor(themeId), intensity);
            Assert.Equal(s.ShellBase, Of(head.Background));
            Assert.Equal(s.ShellEdge, Of(head.BorderBrush));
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
