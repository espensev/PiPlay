using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests.Ui;

/// <summary>
/// The Popout names the view that is shown, whatever YouTube's page does with the one that was asked for
/// (spec 10.4). The window's own page bridges run here, on a browser that does what a test says.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class PopoutViewTests
{
    private const PopoutPresentation Standard = PopoutPresentation.Standard;
    private const PopoutPresentation Focused = PopoutPresentation.Focused;
    private const string DidNotOpen = "The Focused view did not open.";
    private const string VideoPagesOnly = "The Focused view works on video pages only.";
    private const string Channel = "https://www.youtube.com/@BlenderOfficial";
    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";
    private static readonly string First = Watch("trackAAAA01");
    private static readonly string Second = Watch("trackBBBB02");
    private static YouTubeTarget Target(string id) => new() { VideoId = id };

    /// <summary>A Popout that has started, with its first page loaded.</summary>
    private sealed class Popout
    {
        public readonly StandInBrowser Browser = new();
        public readonly PlayerWindow Window;
        /// <summary>What the main window's card was told, in order.</summary>
        public readonly List<PopoutPresentation> Told = [];
        private long _now = 1_000_000;

        public Popout(PopoutPresentation asked = Standard, Action<StandInBrowser>? page = null, bool loaded = true)
        {
            Window = new PlayerWindow(null!, First, false, null, 960, 540, presentation: asked) { Clock = () => _now };
            Browser.OpenIn((WebView2)Window.FindName("Player"));
            Window.StartBrowserForTests = () => Task.CompletedTask;
            Window.ViewOrPinChanged += (_, _) => Told.Add(Window.Presentation);
            page?.Invoke(Browser);
            _ = Window.InitializePlayerAsync();
            Browser.Settle();
            Assert.Equal([First], Browser.Visited);
            if (loaded) Browser.Load();
        }

        public void Press()
        {
            PopoutView.Press(Window);
            Browser.Settle();
        }

        /// <summary>Time passes, as the window's own second hand sees it.</summary>
        public void After(int milliseconds)
        {
            for (var end = _now + milliseconds; _now < end;)
            {
                _now = Math.Min(_now + 1_000, end);
                Window.Watch();
                Browser.Settle();
            }
        }

        private T Named<T>(string name) => (T)Window.FindName(name);
        public string? Line => Named<Border>("PopoutNotice").Visibility == Visibility.Visible
            ? Named<TextBlock>("PopoutNoticeText").Text : null;
        public Button LineButton => Named<Button>("PopoutNoticeButton");
        public bool HasBar => Named<Border>("ChromeStrip").Visibility == Visibility.Visible;

        /// <summary>The button, its tooltip, its name for a screen reader, the event's value and the bar all say this.</summary>
        public void Shows(PopoutPresentation view, string? line = null)
        {
            var button = Named<ToggleButton>("PresentationToggle");
            var label = view == Focused ? "Switch to Standard view" : "Switch to Focused view";
            Assert.Equal((view, view == Focused, label, label, line),
                (Window.Presentation, button.IsChecked, button.ToolTip, AutomationProperties.GetName(button), Line));
        }

        /// <summary>The page has the controls, and the window's bar is away; or the other way round.</summary>
        public void HasControlsOnce(bool inPage)
        {
            Assert.Equal(inPage, Browser.HasOverlay);
            Assert.Equal(!inPage, HasBar);
        }
    }

    private static void Run(Action<Popout> test, PopoutPresentation asked = Standard,
        Action<StandInBrowser>? page = null, bool loaded = true) => StaTestThread.Invoke(() =>
    {
        var popout = new Popout(asked, page, loaded);
        try { test(popout); }
        finally { popout.Window.Close(); }
    });

    // --- Asked and shown ---

    [Fact]
    public void Pressing_opens_the_Focused_view_and_pressing_again_leaves_it() => Run(p =>
    {
        p.Shows(Standard);
        p.Press();
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);

        p.Press();
        p.Shows(Standard);
        p.HasControlsOnce(inPage: false);
        Assert.Equal([Focused, Standard], p.Told);
    });

    [Fact]
    public void Until_the_page_has_opened_it_everything_says_Standard() => Run(p =>
    {
        p.Browser.IsStuck = true;
        p.Press();
        p.Shows(Standard);
        Assert.Empty(p.Told);

        p.Browser.IsStuck = false;
        p.Browser.AnswerNow();
        p.Browser.Settle();
        p.Shows(Focused);
        Assert.Equal([Focused], p.Told);
    });

    [Theory]
    [InlineData("its script")]
    [InlineData("its overlay")]
    [InlineData("the drag script")]
    public void A_page_that_refuses_is_told_and_leaves_Standard(string what) => Run(p =>
    {
        p.Press();
        p.After(PopoutViewState.PatienceMs);
        p.Shows(Standard, DidNotOpen);
        p.HasControlsOnce(inPage: false);
        Assert.Empty(p.Told);

        // The page has changed its mind, and says nothing: only a press or another page tries again.
        (p.Browser.TakesFocused, p.Browser.ShowsFocused, p.Browser.TakesDrag) = (true, true, true);
        p.After(PopoutViewState.PatienceMs);
        p.Shows(Standard, DidNotOpen);

        p.LineButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        p.Browser.Settle();
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);
        Assert.Equal([Focused], p.Told);
    }, page: browser =>
    {
        browser.TakesFocused = what != "its script";
        browser.ShowsFocused = what != "its overlay";
        browser.TakesDrag = what != "the drag script";
    });

    [Fact]
    public void A_browser_that_takes_no_scripts_is_told_as_well_and_the_next_press_tries_again() => Run(p =>
    {
        p.Press();
        p.Shows(Standard, DidNotOpen);
        p.HasControlsOnce(inPage: false);

        p.Browser.RefusesScripts = false;
        p.Press();
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);
    }, page: browser => browser.RefusesScripts = true);

    [Fact]
    public void The_line_goes_after_ten_seconds_and_comes_back_when_the_next_try_fails() => Run(p =>
    {
        p.Press();
        p.Shows(Standard, DidNotOpen);
        Assert.Equal("Try again", p.LineButton.Content);
        p.After(9_000);
        p.Shows(Standard, DidNotOpen);
        p.After(1_000);
        p.Shows(Standard);

        p.Press();
        p.Shows(Standard, DidNotOpen);
    }, page: browser => browser.TakesFocused = false);

    [Fact]
    public void Two_quick_presses_end_in_the_view_the_button_named_twice() => Run(p =>
    {
        PopoutView.Press(p.Window);
        PopoutView.Press(p.Window);
        p.Browser.Settle();
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);
        Assert.Equal([Focused], p.Told);
    });

    [Fact]
    public void Standard_wins_over_an_answer_that_is_on_its_way() => Run(p =>
    {
        PopoutView.Press(p.Window);                                   // the page's answers are still in the queue
        p.Window.HandleFocusedActionForTests(PlayerFirstSurfaceProtocol.ActionTogglePresentation);
        p.Browser.Settle();
        p.After(PopoutViewState.PatienceMs);
        p.Shows(Standard);
        p.HasControlsOnce(inPage: false);
    });

    // --- Pages ---

    [Fact]
    public void A_Popout_that_opens_Focused_says_so_once_it_is() => Run(p =>
    {
        p.Shows(Standard);
        p.Browser.Start();
        p.Browser.ShowContent();
        p.After(60_000);
        p.Shows(Standard);
        p.Browser.Finish();
        p.Shows(Focused);
        Assert.Equal([Focused], p.Told);
    }, asked: Focused, loaded: false);

    [Fact]
    public void A_press_while_the_page_loads_counts_once_it_has_loaded() => Run(p =>
    {
        p.Browser.Start(Second);
        p.Press();
        p.Browser.ShowContent();
        p.Shows(Standard);
        p.Browser.Finish();
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);
        Assert.Equal([Focused], p.Told);
    });

    [Fact]
    public void From_video_to_video_nothing_flickers() => Run(p =>
    {
        p.Press();
        p.Told.Clear();

        p.Browser.Start(Second);
        p.Shows(Focused);
        Assert.True(p.HasBar);   // the page takes its buttons away, so the window brings its own
        p.Browser.ShowContent();
        p.After(14_000);
        p.Shows(Focused);
        p.Browser.Finish();
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);
        Assert.Empty(p.Told);
    });

    [Fact]
    public void Leaving_it_while_the_next_page_loads_stays_left() => Run(p =>
    {
        p.Press();
        p.Browser.Start(Second);
        p.Press();
        p.Shows(Standard);
        p.Browser.ShowContent();
        p.Browser.Finish();
        p.Shows(Standard);
        p.HasControlsOnce(inPage: false);
    });

    [Fact]
    public void The_next_video_tries_again_by_itself() => Run(p =>
    {
        p.Press();
        p.Shows(Standard, DidNotOpen);

        p.Browser.TakesFocused = true;
        p.Browser.Load(Second);
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);
    }, page: browser => browser.TakesFocused = false);

    [Fact]
    public void A_channel_page_is_told_and_the_next_video_opens_Focused_without_a_page_load() => Run(p =>
    {
        p.Press();
        p.Browser.DropOverlay(says: false);
        p.Browser.MoveTo(Channel);
        p.After(1_000);
        p.Shows(Standard, VideoPagesOnly);
        Assert.Equal(Visibility.Collapsed, p.LineButton.Visibility);
        p.HasControlsOnce(inPage: false);

        p.Press();
        p.Shows(Standard, VideoPagesOnly);   // pressing there tells it again

        p.Browser.ShowsFocused = true;
        p.Browser.MoveTo(Second);
        p.Shows(Focused);
        p.HasControlsOnce(inPage: true);
        Assert.Equal([Focused, Standard, Focused], p.Told);
    });

    [Fact]
    public void An_address_that_only_grows_a_time_is_not_another_try() => Run(p =>
    {
        p.Press();
        var tries = p.Browser.OverlayTries;
        p.Browser.TakesFocused = true;
        p.Browser.MoveTo(First + "&t=40s");
        p.Shows(Standard, DidNotOpen);
        Assert.Equal(tries, p.Browser.OverlayTries);
    }, page: browser => browser.TakesFocused = false);

    // --- Later ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_page_that_loses_the_controls_gets_the_bar_back_and_then_the_line(bool says) => Run(p =>
    {
        p.Press();
        p.Browser.DropOverlay(says);
        p.After(1_000);
        Assert.True(p.HasBar);
        p.Shows(Focused);          // it may bring them back
        p.After(PopoutViewState.PatienceMs);
        p.Shows(Standard, DidNotOpen);
        Assert.Equal([Focused, Standard], p.Told);
    });

    [Fact]
    public void A_page_that_brings_the_controls_back_says_nothing() => Run(p =>
    {
        p.Press();
        p.Browser.DropOverlay(says: true);
        p.After(2_000);
        p.Browser.RestoreOverlay();
        p.HasControlsOnce(inPage: true);
        p.After(20_000);
        p.Shows(Focused);
        Assert.Equal([Focused], p.Told);
    });

    [Fact]
    public void A_page_that_stops_answering_gets_the_bar_back() => Run(p =>
    {
        p.Press();
        p.Browser.IsStuck = true;
        p.After(1_000);
        Assert.False(p.HasBar);
        StaTestThread.PumpFor(5_500);   // the page has five real seconds to answer
        Assert.True(p.HasBar);
        p.After(PopoutViewState.PatienceMs);
        p.Shows(Standard, DidNotOpen);
    });

    [Fact]
    public void Closing_while_the_page_still_answers_is_quiet() => StaTestThread.Invoke(() =>
    {
        var p = new Popout();
        PopoutView.Press(p.Window);
        p.Window.Close();
        p.Browser.Settle();
        p.Window.Watch();
        p.Browser.Settle();
        Assert.Empty(p.Told);
        Assert.Null(p.Line);
    });

    // --- A profile in an open Popout ---

    [Fact]
    public void A_profile_that_wants_Focused_gets_it_on_its_own_page() => Run(p =>
    {
        p.Window.RetargetInPlace(Target("trackBBBB02"), topmost: true, bounds: null, Focused);
        p.Browser.Settle();
        p.Shows(Standard);
        Assert.False(p.Browser.HasOverlay);   // not on the page it leaves
        Assert.Equal([Standard], p.Told);     // the Pin

        p.Browser.Load();
        p.Shows(Focused);
        Assert.Equal([Standard, Focused], p.Told);
    });

    [Fact]
    public void A_profile_that_wants_Focused_is_told_when_its_page_refuses() => Run(p =>
    {
        p.Window.RetargetInPlace(Target("trackBBBB02"), topmost: false, bounds: null, Focused);
        p.Browser.Load();
        p.Shows(Standard, DidNotOpen);
        Assert.Equal(Focused, p.Window.AskedViewForTests);
    }, page: browser => browser.TakesFocused = false);

    [Fact]
    public void A_profile_that_wants_Standard_has_it_at_once_and_as_one_change() => Run(p =>
    {
        p.Press();
        p.Told.Clear();
        p.Window.RetargetInPlace(Target("trackBBBB02"), topmost: true, bounds: null, Standard);
        p.Shows(Standard);
        Assert.Equal([Standard], p.Told);
        p.Browser.Settle();
        p.Browser.Load();
        p.Shows(Standard);
        p.HasControlsOnce(inPage: false);
        Assert.Equal([Standard], p.Told);
    });

    [Fact]
    public void A_playlist_profile_shows_its_view_on_its_first_video() => Run(p =>
    {
        var list = new YouTubeTarget { PlaylistId = "PLtest0123456789" };
        p.Window.RetargetInPlace(list, topmost: false, bounds: null, Focused);
        p.Browser.Load();                                   // the list's own page, where nothing is told
        p.Shows(Standard);
        p.Browser.Load(Watch("trackBBBB02") + "&list=PLtest0123456789");
        p.Shows(Focused);
        Assert.Equal([Focused], p.Told);
    });
}
