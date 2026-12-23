using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests.Ui;

/// <summary>The Popout's top bar: what it shows at each width, and what its buttons do.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class PopoutStripTests
{
    private static readonly string[] AllButtons =
        ["SaveProfileButton", "SettingsButton", "PresentationToggle", "FadeToggle", "PinToggle", "ExpandButton", "CloseButton"];
    private static readonly string[] WithoutSaveAndSettings =
        ["PresentationToggle", "FadeToggle", "PinToggle", "ExpandButton", "CloseButton"];
    private static readonly string[] Essential =
        ["PresentationToggle", "PinToggle", "ExpandButton", "CloseButton"];

    private const string LongTitle =
        "BEST OF 1990s UK GARAGE: two hours of old school classics, remastered and mixed without a break";

    private static PlayerWindow NewPlayer() =>
        new(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540);

    private static T Named<T>(PlayerWindow w, string name) where T : class => Assert.IsType<T>(w.FindName(name));

    // Lay the window's content out at a width without ever showing the window.
    private static void Layout(PlayerWindow w, double width)
    {
        var content = (FrameworkElement)w.Content;
        content.Measure(new Size(width, 400));
        content.Arrange(new Rect(0, 0, width, 400));
        content.UpdateLayout();
    }

    /// <summary>The buttons on the bar, left to right.</summary>
    private static string[] Shown(PlayerWindow w) => AllButtons
        .Select(name => (Name: name, Button: (FrameworkElement)w.FindName(name)))
        .Where(x => x.Button.Visibility == Visibility.Visible)
        .OrderBy(x => x.Button.TranslatePoint(new Point(), (UIElement)w.Content).X)
        .Select(x => x.Name)
        .ToArray();

    [Theory]
    [InlineData(960, "all")]
    [InlineData(460, "all")]
    [InlineData(440, "no-save-settings")]
    [InlineData(400, "no-save-settings")]
    [InlineData(380, "essential")]
    [InlineData(320, "essential")]
    public void A_narrow_bar_drops_buttons_in_order_and_keeps_the_title_readable(double width, string expected) =>
        StaTestThread.Invoke(() =>
        {
            var w = NewPlayer();
            w.SetStageTitle(LongTitle);
            Layout(w, width);

            Assert.Equal(
                expected switch { "all" => AllButtons, "no-save-settings" => WithoutSaveAndSettings, _ => Essential },
                Shown(w));
            if (expected != "essential")
            {
                var title = Named<TextBlock>(w, "PopoutTitleText");
                Assert.True(title.ActualWidth >= 200, $"Title got {title.ActualWidth} DIP at {width}.");
            }
            // Every button left on the bar is whole.
            Assert.All(Shown(w), name => Assert.Equal(30, ((FrameworkElement)w.FindName(name)).ActualWidth));
            var close = Named<Button>(w, "CloseButton");
            Assert.True(close.TranslatePoint(new Point(close.ActualWidth, 0), (UIElement)w.Content).X <= width);
            w.Close();
        });

    [Fact]
    public void A_bar_that_widens_again_brings_the_buttons_back() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        Layout(w, 320);
        Layout(w, 960);
        Assert.Equal(AllButtons, Shown(w));
        w.Close();
    });

    [Fact]
    public void A_long_title_trims_with_an_ellipsis_and_hovering_the_bar_shows_all_of_it() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var handle = Named<Border>(w, "ChromeDragHandle");
        Assert.Equal("Drag to move the Popout", handle.ToolTip);

        w.SetStageTitle(LongTitle + " - YouTube");
        Layout(w, 640);

        var title = Named<TextBlock>(w, "PopoutTitleText");
        var buttons = Named<StackPanel>(w, "ChromeButtons");
        var full = new FormattedText(LongTitle, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(title.FontFamily, title.FontStyle, title.FontWeight, title.FontStretch),
            title.FontSize, Brushes.White, 1.0).Width;
        Assert.Equal(TextTrimming.CharacterEllipsis, title.TextTrimming);
        // Trimmed, not merely clipped: the text was given less room than it wants, and ends before the buttons.
        Assert.True(title.ActualWidth < full);
        Assert.True(title.TranslatePoint(new Point(title.ActualWidth, 0), handle).X <= handle.ActualWidth);
        Assert.True(handle.ActualWidth <= 640 - buttons.ActualWidth);
        Assert.Equal(LongTitle, handle.ToolTip);

        w.SetStageTitle(null);
        Assert.Equal("Drag to move the Popout", handle.ToolTip);
        w.Close();
    });

    [Fact]
    public void A_focused_button_that_has_to_go_hands_focus_to_the_view_button() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        (w.Left, w.Top) = (-30000, -30000);
        w.ShowActivated = false;
        try
        {
            w.Show();
            w.Width = 960;
            w.UpdateLayout();
            var save = Named<Button>(w, "SaveProfileButton");
            Assert.Same(save, Keyboard.Focus(save));

            w.Width = 320;
            w.UpdateLayout();

            Assert.NotEqual(Visibility.Visible, save.Visibility);
            Assert.Same(w.FindName("PresentationToggle"), Keyboard.FocusedElement);
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Save_and_settings_on_the_bar_raise_the_requests_the_Source_listens_for() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var requests = new List<string>();
        w.SaveProfileRequested += (_, _) => requests.Add("save");
        w.SettingsRequested += (_, _) => requests.Add("settings");

        Named<Button>(w, "SaveProfileButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Named<Button>(w, "SettingsButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.Equal(["save", "settings"], requests);
        w.Close();
    });

    [Fact]
    public void The_eye_rests_plain_while_fading_and_is_marked_once_stopped() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var eye = Named<ToggleButton>(w, "FadeToggle");
        Layout(w, 960);
        var icon = Assert.IsType<LineIcon>(eye.Template.FindName("icon", eye));
        var accent = ToggleAccent.GetCheckedBrush(eye);
        var resting = (Brush)w.FindResource("TextPrimary");
        Assert.Same(resting, icon.Foreground);

        eye.IsChecked = false;
        w.UpdateLayout();
        Layout(w, 960);
        Assert.Same(accent, icon.Foreground);

        // The same accent marks Pin when it is on.
        var pin = Named<ToggleButton>(w, "PinToggle");
        var pinIcon = Assert.IsType<LineIcon>(pin.Template.FindName("icon", pin));
        Assert.Same(resting, pinIcon.Foreground);
        pin.IsChecked = true;
        Assert.Same(accent, pinIcon.Foreground);
        w.Close();
    });

    [Fact]
    public void Every_bar_button_draws_its_own_icon() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        Layout(w, 960);

        void Draws(string name, object expected)
        {
            var button = (Control)w.FindName(name);
            var icon = Assert.IsType<LineIcon>(button.Template.FindName("icon", button));
            Assert.Same(expected, icon.Data);
            Assert.True(icon.Data!.Bounds is { Width: > 8, Height: > 8 }, $"{name} draws nothing to speak of.");
            Assert.True(icon.ActualWidth >= 15 && icon.ActualHeight >= 15, $"{name} icon has no room.");
            Assert.NotNull(icon.Foreground);
        }

        Draws("SaveProfileButton", AppIcons.Star);
        Draws("SettingsButton", w.FindResource("IconSettings"));
        Draws("PresentationToggle", AppIcons.FocusedView);
        Draws("FadeToggle", w.FindResource("IconFade"));
        Draws("PinToggle", w.FindResource("IconPin"));
        Draws("ExpandButton", w.FindResource("IconExpand"));
        Draws("CloseButton", w.FindResource("IconClose"));

        Named<Button>(w, "ExpandButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Layout(w, 960);
        Draws("ExpandButton", w.FindResource("IconRestore"));
        w.Close();
    });

    [Fact]
    public void The_star_says_whether_the_page_is_saved_in_every_view() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        Layout(w, 960);
        var star = Named<Button>(w, "SaveProfileButton");
        LineIcon Icon(string name) =>
            Assert.IsType<LineIcon>(((Control)w.FindName(name)).Template.FindName("icon", (Control)w.FindName(name)));

        void Says(bool saved)
        {
            var label = saved ? "Saved. Edit this profile" : "Save as profile";
            Assert.Equal(label, star.ToolTip);
            Assert.Equal(label, System.Windows.Automation.AutomationProperties.GetName(star));
            Assert.Equal(saved, Icon("SaveProfileButton").IsFilled);
            Assert.Same(AppIcons.Star, Icon("SaveProfileButton").Data);
            // The Focused view's own star hears it through this script.
            Assert.Contains($"pageSaved: {(saved ? "true" : "false")}",
                PlayerFirstSurfaceBridge.ConfigurationScript(w.FocusedSurfaceAppearance));
            Assert.All(new[] { "SettingsButton", "ExpandButton", "CloseButton" }, name => Assert.False(Icon(name).IsFilled));
        }

        Says(false);
        w.ShowPageSaved(true);
        Says(true);

        // A page load, the other view and a Pin say nothing about profiles.
        w.CompleteNavigationForTests(w.BeginNavigationForTests(), succeeded: true);
        PopoutView.Press(w);
        PopoutView.Opens(w);
        Named<ToggleButton>(w, "PinToggle").IsChecked = true;
        PopoutView.Press(w);
        Says(true);

        w.ShowPageSaved(false);
        Says(false);
        w.Close();
    });

    [Fact]
    public void The_view_button_says_where_it_goes() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var view = Named<AskingToggle>(w, "PresentationToggle");
        void Says(string label, bool pressed) => Assert.Equal((label, label, pressed),
            (view.ToolTip, System.Windows.Automation.AutomationProperties.GetName(view), view.IsChecked));
        Says("Switch to Focused view", false);

        PopoutView.Press(w);
        Says("Switch to Focused view", false);   // YouTube's page has not answered yet
        PopoutView.Opens(w);
        Says("Switch to Standard view", true);
        PopoutView.Press(w);
        Says("Switch to Focused view", false);
        w.Close();
    });

    [Fact]
    public void ViewOrPinChanged_follows_every_route_and_reports_the_new_state() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var seen = new List<(PopoutPresentation View, bool Pinned)>();
        // Each event is one change, read after both values have settled.
        w.ViewOrPinChanged += (_, _) => seen.Add((w.Presentation, w.Topmost));
        var target = new YouTubeTarget { VideoId = "dQw4w9WgXcQ" };

        // Bar buttons.
        Named<ToggleButton>(w, "PinToggle").IsChecked = true;
        PopoutView.Press(w);
        PopoutView.Opens(w);
        // Overlay request.
        w.HandleFocusedActionForTests(PlayerFirstSurfaceProtocol.ActionPinToggle);
        // Retarget, changing both, is one change.
        w.RetargetInPlace(target, topmost: true, bounds: null, PopoutPresentation.Standard);
        // Retarget that changes neither stays quiet.
        w.RetargetInPlace(target, topmost: true, bounds: null, PopoutPresentation.Standard);
        // Retarget that changes only the view, then only the Pin. The page opens the Focused view.
        w.RetargetInPlace(target, topmost: true, bounds: null, PopoutPresentation.Focused);
        PopoutView.Opens(w);
        w.RetargetInPlace(target, topmost: false, bounds: null, PopoutPresentation.Focused);

        Assert.Equal(
            [
                (PopoutPresentation.Standard, true),
                (PopoutPresentation.Focused, true),
                (PopoutPresentation.Focused, false),
                (PopoutPresentation.Standard, true),
                (PopoutPresentation.Focused, true),
                (PopoutPresentation.Focused, false),
            ],
            seen);
        w.Close();
    });
}
