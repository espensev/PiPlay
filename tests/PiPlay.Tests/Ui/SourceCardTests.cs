using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>The card the Source Window shows while the video plays in the Popout.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SourceCardTests : IDisposable
{
    private const string FirstId = "trackAAAA01";
    private const string SecondId = "trackBBBB02";
    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";

    private const string LongTitle =
        "BEST OF 1990s UK GARAGE: two hours of old school classics, remastered and mixed without a break";

    private static MainWindow Window(params Profile[] profiles) =>
        new(new AppSettings { Profiles = [.. profiles] });

    private static PlayerWindow Popout(
        string id, bool pinned = false, PopoutPresentation view = PopoutPresentation.Standard) =>
        new(null!, Watch(id), pinned, null, 960, 540, presentation: view);

    private static T Named<T>(MainWindow main, string name) where T : FrameworkElement => (T)main.FindName(name);

    /// <summary>The card's lines a user can see, top to bottom.</summary>
    private static string[] Lines(MainWindow main) =>
        new[] { "PlaceholderBadgeText", "PlaceholderTitleText", "PlaceholderStateText", "PlaceholderNoteText" }
            .Select(name => Named<TextBlock>(main, name))
            .Where(line => line.Visibility == Visibility.Visible)
            .Select(line => line.Text)
            .ToArray();

    [Fact]
    public void The_card_names_the_video_once_its_title_is_known() => StaTestThread.Invoke(() =>
    {
        var main = Window();
        var player = Popout(FirstId);
        main.AttachPlayerForTests(player);
        Assert.Equal(["Playing in the Popout", "Standard"], Lines(main));

        player.SetStageTitle(LongTitle + " - YouTube");
        Assert.Equal(["Playing in the Popout", LongTitle, "Standard"], Lines(main));
        Assert.Equal(LongTitle, Named<TextBlock>(main, "PlaceholderTitleText").ToolTip);

        player.SetStageTitle(null);   // the next page has not said yet
        Assert.Equal(["Playing in the Popout", "Standard"], Lines(main));
    });

    [Theory]
    [InlineData(PopoutPresentation.Standard, false, "Standard", "Focused · On top")]
    [InlineData(PopoutPresentation.Standard, true, "Standard · On top", "Focused")]
    [InlineData(PopoutPresentation.Focused, false, "Focused", "Standard · On top")]
    [InlineData(PopoutPresentation.Focused, true, "Focused · On top", "Standard")]
    public void The_card_says_how_the_Popout_opened_and_follows_its_buttons(
        PopoutPresentation view, bool pinned, string opened, string after) => StaTestThread.Invoke(() =>
    {
        var main = Window();
        var player = Popout(FirstId, pinned, view);
        if (view == PopoutPresentation.Focused) PopoutView.Opens(player);

        main.AttachPlayerForTests(player);
        Assert.Equal(["Playing in the Popout", opened], Lines(main));

        var pin = (ToggleButton)player.FindName("PinToggle");
        pin.IsChecked = pin.IsChecked != true;
        PopoutView.Press(player);
        if (view == PopoutPresentation.Standard) PopoutView.Opens(player);
        Assert.Equal(["Playing in the Popout", after], Lines(main));
    });

    [Fact]
    public void A_closed_Popout_never_changes_the_card_of_the_next_one() => StaTestThread.Invoke(() =>
    {
        var main = Window(new Profile { Name = "First", Url = Watch(FirstId) });
        var (closed, open) = (Popout(FirstId), Popout(SecondId));
        main.AttachPlayerForTests(closed);
        closed.SetStageTitle("First video");
        Assert.Equal("Edit profile", Named<Button>(main, "PlaceholderSaveProfileButton").Content);

        main.AttachPlayerForTests(open);
        Assert.Equal(["Playing in the Popout", "Standard"], Lines(main));   // not the first one's title
        open.SetStageTitle("Second video");

        closed.SetStageTitle("First video again");
        ((ToggleButton)closed.FindName("PinToggle")).IsChecked = true;
        PopoutView.Press(closed);
        PopoutView.Opens(closed);
        closed.TryRetargetForNewWindow(Watch(FirstId));

        Assert.Equal(["Playing in the Popout", "Second video", "Standard"], Lines(main));
        Assert.Equal("Save as profile", Named<Button>(main, "PlaceholderSaveProfileButton").Content);
    });

    [Fact]
    public void The_cards_save_button_edits_a_video_that_is_already_saved() => StaTestThread.Invoke(() =>
    {
        var main = Window(new Profile { Name = "First", Url = Watch(FirstId) });
        var asked = new List<string>();
        main.AskSaveProfile = (_, request) => { asked.Add("save " + request.Url); return null; };
        main.AskEditProfile = (_, request) => { asked.Add("edit " + request.Profile.Name); return null; };
        var player = Popout(SecondId);
        main.AttachPlayerForTests(player);
        main.ShowSourcePlaceholder(true);
        var button = Named<Button>(main, "PlaceholderSaveProfileButton");

        void Expect(string says, string tip)
        {
            Assert.True(button.IsEnabled);
            Assert.Equal((says, says, tip), (button.Content, AutomationProperties.GetName(button), button.ToolTip));
        }

        Expect("Save as profile", "Save the active Popout video or playlist as a profile");
        UiInput.Click(button);

        player.TryRetargetForNewWindow(Watch(FirstId));
        Expect("Edit profile", "Saved. Edit this profile");
        UiInput.Click(button);

        Assert.Equal(["save " + Watch(SecondId), "edit First"], asked);
    });

    [Fact]
    public void The_cards_save_button_says_why_it_is_off() => StaTestThread.Invoke(() =>
    {
        var main = Window();
        main.AttachPlayerForTests(new PlayerWindow(null!, "https://www.youtube.com/", false, null, 960, 540));
        main.ShowSourcePlaceholder(true);
        var button = Named<Button>(main, "PlaceholderSaveProfileButton");

        Assert.False(button.IsEnabled);
        Assert.Equal("Open a video, playlist or channel to save it", button.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(button));
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_card_keeps_its_width_and_holds_a_long_title_and_all_three_buttons(string themeId) =>
        StaTestThread.Invoke(() =>
        {
            ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings { ThemeId = themeId });
            var main = Window();
            var player = Popout(FirstId);
            main.AttachPlayerForTests(player);
            main.ShowSourcePlaceholder(true, "That playlist link couldn't be read - popped out the current video.");
            var card = Named<Border>(main, "PlaceholderCard");
            var title = Named<TextBlock>(main, "PlaceholderTitleText");
            string[] order = ["PlaceholderBringBackButton", "PlaceholderShowPopoutButton", "PlaceholderSaveProfileButton"];

            void LayOut(double width)
            {
                var area = Named<Border>(main, "SourcePlaceholder");
                area.Measure(new Size(width, 428));   // the smallest window under its header
                area.Arrange(new Rect(0, 0, width, 428));
            }

            double Left(FrameworkElement e) => e.TranslatePoint(new Point(), card).X;
            double Right(FrameworkElement e) => e.TranslatePoint(new Point(e.ActualWidth, 0), card).X;

            LayOut(760);
            Assert.Equal(420, card.ActualWidth);

            player.SetStageTitle(LongTitle);
            LayOut(760);
            Assert.Equal(420, card.ActualWidth);
            Assert.True(card.ActualHeight < 428, $"The card is {card.ActualHeight:0} DIP high.");
            var (left, right) = (card.Padding.Left, 420 - card.Padding.Right);
            Assert.InRange(Left(title), left, right);
            Assert.InRange(Right(title), left, right);

            var buttons = order.Select(name => Named<Button>(main, name)).ToArray();
            Assert.Equal(buttons.OrderBy(Left), buttons);
            Assert.True(Left(buttons[0]) >= left && Right(buttons[^1]) <= right,
                $"{themeId}: the buttons run from {Left(buttons[0]):0.0} to {Right(buttons[^1]):0.0}, "
                + $"outside {left}..{right}.");
            Assert.All(buttons, b => Assert.Equal((double)main.FindResource("DensityControlHeight"), b.ActualHeight));

            LayOut(300);
            Assert.Equal(300, card.ActualWidth);   // never wider than the window
        });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Every_line_on_the_card_is_readable_with_any_accent(string themeId) => StaTestThread.Invoke(() =>
    {
        var main = Window();
        main.AttachPlayerForTests(Popout(FirstId));
        main.ShowSourcePlaceholder(true, "A note");
        string[] accents =
            [.. ThemeCatalog.AccentOptions.Select(o => o.HexColor), "#000000", "#0000FF", "#8B0000", "#FFFF00", "#FFFFFF"];

        foreach (var accent in accents)
            foreach (var intensity in new[] { 0, 50, 100 })
            {
                ThemeResourceApplier.Apply(Application.Current.Resources,
                    new ThemeSettings { ThemeId = themeId, AccentColor = accent, AccentIntensity = intensity });
                var card = ((SolidColorBrush)Named<Border>(main, "PlaceholderCard").Background).Color;
                foreach (var name in new[] { "PlaceholderBadgeText", "PlaceholderStateText", "PlaceholderNoteText" })
                {
                    var text = ((SolidColorBrush)Named<TextBlock>(main, name).Foreground).Color;
                    var ratio = ThemeColors.ContrastRatio(text, card);
                    Assert.True(ratio >= 4.5, $"{themeId} {accent} @{intensity} {name}: {ratio:0.00}:1");
                }
            }
    });

    public void Dispose() => StaTestThread.Invoke(() =>
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings()));
}
