using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Models;
using PiPlay.Services;
using static PiPlay.Tests.StandInPopout;

namespace PiPlay.Tests.Ui;

/// <summary>
/// The Popout names the view that is shown, whatever YouTube's page does with the one that was asked for
/// (spec 10.4). The window's own page bridges run here, on a browser that does what a test says, when it says.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class PopoutViewTests
{
    private const PopoutPresentation Standard = PopoutPresentation.Standard;
    private const PopoutPresentation Focused = PopoutPresentation.Focused;
    private const string DoesNotWork = "The Focused view does not work right now.";
    private const string NotOnThisPage = "This page has no Focused view.";
    private const string Channel = "https://www.youtube.com/@BlenderOfficial";
    private static readonly YouTubeTarget SecondTarget = new() { VideoId = "trackBBBB02" };

    private static void LeaveInPage(StandInPopout p) =>
        p.Browser.PressInPage(PlayerFirstSurfaceProtocol.ActionTogglePresentation);

    // --- Asked and shown ---

    [Fact]
    public void Pressing_opens_the_Focused_view_and_the_button_in_the_page_leaves_it() => Run(p =>
    {
        p.EndsIn(Standard);
        var button = p.Named<ToggleButton>("PresentationToggle");
        p.Window.Show();
        Assert.Same(button, Keyboard.Focus(button));
        p.Press();
        p.EndsIn(Focused);
        Assert.Same(p.Named<WebView2>("Player"), Keyboard.FocusedElement);   // Space is for the video now
        LeaveInPage(p);
        p.EndsIn(Standard);
        p.Press();
        p.EndsIn(Focused);
        Assert.Equal([Focused, Standard, Focused], p.Told);
    });

    [Fact]
    public void Until_the_page_has_opened_it_everything_says_Standard() => Run(p =>
    {
        p.Browser.IsBusy = true;
        p.Press();
        p.EndsIn(Standard);
        Assert.Empty(p.Told);

        p.Browser.IsBusy = false;
        p.Browser.Settle();
        p.EndsIn(Focused);
        Assert.Equal([Focused], p.Told);
    });

    [Theory]
    [InlineData("the drag script")]
    [InlineData("the Focused script")]
    [InlineData("the buttons")]
    public void A_page_that_refuses_is_told_and_only_the_next_press_tries_again(string what) => Run(p =>
    {
        void Page(bool takes) => (p.Browser.TakesDrag, p.Browser.TakesFocused, p.Browser.ShowsFocused) =
            (takes || what != "the drag script", takes || what != "the Focused script", takes || what != "the buttons");
        Page(takes: false);
        p.Browser.Load();
        p.Press();
        p.After(PopoutViewState.PatienceMs);
        p.EndsIn(Standard, DoesNotWork);
        Assert.Empty(p.Told);
        Assert.Equal(what != "the drag script", p.Browser.Asked.Contains("open"));   // nor is it asked for the buttons

        Page(takes: true);
        p.After(4_000);
        p.EndsIn(Standard, DoesNotWork);

        p.PressOnLine();
        p.EndsIn(Focused);
        Assert.Equal([Focused], p.Told);
    });

    [Fact]
    public void A_browser_that_takes_no_scripts_is_told_as_well() => Run(p =>
    {
        p.Press();
        p.EndsIn(Standard, DoesNotWork);

        p.Browser.RefusesScripts = false;
        p.Press();
        p.EndsIn(Focused);
    }, page: browser => browser.RefusesScripts = true);

    [Fact]
    public void The_line_goes_after_ten_seconds_and_comes_back_when_the_next_try_fails() => Run(p =>
    {
        p.Press();
        p.EndsIn(Standard, DoesNotWork);
        Assert.Equal("Try again", p.LineAnswer);
        p.After(9_000);
        p.EndsIn(Standard, DoesNotWork);
        p.After(1_000);
        p.EndsIn(Standard);

        p.Press();
        p.EndsIn(Standard, DoesNotWork);
        p.Press();
        p.EndsIn(Standard, DoesNotWork);
    }, page: browser => browser.TakesFocused = false);

    [Fact]
    public void Two_quick_presses_end_in_the_view_the_button_named_twice() => Run(p =>
    {
        PopoutView.Press(p.Window);
        PopoutView.Press(p.Window);
        p.Browser.Settle();
        p.EndsIn(Focused);
        Assert.Equal([Focused], p.Told);
    });

    [Fact]
    public void The_second_click_of_a_double_click_presses_nothing_that_has_just_come_up() => Run(p =>
    {
        bool Reaches(string name)
        {
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            p.Named<UIElement>(name).RaiseEvent(press);
            return !press.Handled;
        }
        Assert.True(Reaches("FadeToggle"));   // a bar that was there all the time

        p.Press();
        LeaveInPage(p);
        Assert.False(Reaches("FadeToggle"));
        Assert.False(Reaches("PopoutTitleText"));   // nor does it move the window
        Assert.True(Reaches("PopoutNoticeButton"));

        p.After(500);
        Assert.False(Reaches("FadeToggle"));
        p.After(100);
        Assert.True(Reaches("FadeToggle"));
    });

    // --- Answers that come late ---

    public static TheoryData<string, string> LateAnswers
    {
        get
        {
            var all = new TheoryData<string, string>();
            foreach (var late in new[] { "the page", "the drag script", "the Focused script", "the opening", "only its answer", "only its word" })
                foreach (var meanwhile in new[] { "nothing", "given up", "pressed again", "Standard", "another page", "closed" })
                    all.Add(late, meanwhile);
            return all;
        }
    }

    /// <summary>
    /// The page is asked twice, to let the window be moved by its video and to open the buttons. It answers
    /// both, and says so once more when the buttons are there. Whichever comes late finds what was decided
    /// meanwhile.
    /// </summary>
    [Theory]
    [MemberData(nameof(LateAnswers))]
    public void What_comes_late_changes_nothing_that_was_decided_meanwhile(string late, string meanwhile) => StaTestThread.Invoke(() =>
    {
        var p = new StandInPopout(loaded: false);
        try
        {
            void Hold(bool held)
            {
                p.Browser.IsBusy = held && late == "the page";
                p.Browser.HoldsAnswers = held && late is not ("the page" or "only its word");
                p.Browser.HoldsMessages = held && late is "the opening" or "only its word";
            }
            if (late == "the drag script") Hold(true);
            p.Browser.Load();
            if (late.Contains("its") || late == "the opening") { p.Press(); LeaveInPage(p); }   // the browser has the script now
            p.Told.Clear();
            Hold(true);
            p.Press();
            if (meanwhile is "given up" or "pressed again") p.After(PopoutViewState.PatienceMs);

            // The page's own word is enough. The window asks every second, so a word that got lost is not missed.
            var isOpen = late == "only its answer" || late == "only its word" && meanwhile is "given up" or "pressed again";
            if (isOpen) p.EndsIn(Focused);
            else p.Says(Standard, meanwhile is "given up" or "pressed again" ? DoesNotWork : null);

            if (meanwhile == "pressed again" && !isOpen) p.Press();
            if (meanwhile == "Standard") p.Window.HandleFocusedActionForTests(PlayerFirstSurfaceProtocol.ActionTogglePresentation);
            if (meanwhile == "another page") { p.Browser.Start(Second); p.Browser.ShowContent(); }
            if (meanwhile == "closed") p.Window.Close();
            var told = p.Told.Count;

            Hold(false);
            p.Browser.Settle();
            if (meanwhile == "another page") p.Browser.Finish();
            p.After(2_000);

            if (meanwhile == "closed")
            {
                Assert.Equal(told, p.Told.Count);
                Assert.Null(p.Line);
                return;
            }
            var stays = meanwhile == "Standard" || meanwhile == "given up" && !isOpen;
            p.EndsIn(stays ? Standard : Focused, stays && meanwhile == "given up" ? DoesNotWork : null);
            Assert.True(p.Told.Count <= (isOpen && stays ? 2 : 1), "The card is told once.");
        }
        finally { p.Close(); }
    });

    /// <summary>The window looks at the page's word a moment after it came. What happened in between makes it an old one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_the_page_said_just_before_does_not_count(bool leavesPage) => Run(p =>
    {
        p.Browser.HoldsMessages = true;
        p.Press();
        p.Browser.HoldsMessages = false;
        p.Browser.Deliver();       // the buttons are there
        if (leavesPage) p.Browser.Start(Second);
        else p.Window.HandleFocusedActionForTests(PlayerFirstSurfaceProtocol.ActionTogglePresentation);
        p.Browser.Settle();
        p.Says(Standard);          // and the bar still is
        if (!leavesPage)
        {
            p.EndsIn(Standard);
            return;
        }
        p.Browser.ShowContent();
        p.Browser.Finish();
        p.EndsIn(Focused);

        // The star was for the page before. This one would get into the profiles instead.
        var saves = 0;
        p.Window.SaveProfileRequested += (_, _) => saves++;
        p.Browser.PostPress(PlayerFirstSurfaceProtocol.ActionSaveProfile);
        p.Browser.Deliver();
        p.Browser.Start(First);
        p.Browser.Settle();
        Assert.Equal(0, saves);
    });

    [Fact]
    public void A_busy_page_is_asked_one_question_at_a_time() => Run(p =>
    {
        p.Press();
        p.Browser.IsBusy = true;
        p.After(4_000);
        Assert.Equal(1, p.Browser.Waiting);
        p.Browser.IsBusy = false;
        p.Browser.Settle();
        p.EndsIn(Focused);
    });

    [Fact]
    public void Only_pages_of_YouTube_get_the_scripts() => Run(p =>
    {
        var core = p.Named<WebView2>("Player").CoreWebView2;
        var drag = PlayerSurfaceDragBridge.CreateAsync(core, 4, 4);
        var focused = PlayerFirstSurfaceBridge.CreateAsync(core, p.Window.FocusedSurfaceAppearance, p.Time);
        p.Browser.Settle();
        using var dragging = drag.Result;
        using var opening = focused.Result;
        p.Browser.Asked.Clear();
        foreach (var leaves in new[] { "before it is asked", "before it has answered" })
        {
            p.Browser.HoldsAnswers = true;
            p.Browser.Address = leaves.Contains("asked") ? "https://example.com/watch?v=trackAAAA01" : First;
            var answers = new[] { dragging.AuthorizeAsync(), opening.OpenAsync(p.Window.FocusedSurfaceAppearance) };
            p.Browser.RunScripts();
            Assert.Equal(leaves.Contains("asked") ? [] : ["drag", "open"], p.Browser.Asked);
            p.Browser.Address = "https://example.com/watch?v=trackAAAA01";
            p.Browser.HoldsAnswers = false;
            p.Browser.Settle();
            Assert.Equal([false, false], Task.WhenAll(answers).Result);
        }
        p.Browser.Address = First;
    });

    /// <summary>A timer that runs for nothing costs power, and one that is not there leaves the window in the dark.</summary>
    [Fact]
    public void The_window_looks_every_second_while_something_can_change_by_itself() => Run(p =>
    {
        void Looks(bool looks) => Assert.Equal(looks, p.Window.IsWatchingForTests);
        Looks(false);
        p.Browser.Start(Second);
        Looks(true);
        p.Browser.ShowContent();
        Looks(true);
        p.Browser.Finish();
        Looks(false);
        p.Press();
        Looks(true);
        LeaveInPage(p);
        Looks(false);
        p.Browser.MoveTo(Channel);
        p.Press();
        Looks(true);
        p.After(10_000);
        Looks(false);

        // Once the video goes back to the main window that is over, and nothing starts it again.
        p.Browser.MoveTo(First);
        p.EndsIn(Focused);
        Looks(true);
        var state = p.Window.CaptureReturnStateNowAsync();
        p.Until(() => state.IsCompleted);
        Looks(false);
        LeaveInPage(p);
        p.Press();
        Looks(false);
    });

    /// <summary>The bridge by itself. The window waits for the drag script in between, so there it cannot come up.</summary>
    [Fact]
    public void A_late_no_to_an_older_opening_does_not_end_the_newer_one() => Run(p =>
    {
        var (browser, appearance) = (p.Browser, p.Window.FocusedSurfaceAppearance);
        var made = PlayerFirstSurfaceBridge.CreateAsync(p.Named<WebView2>("Player").CoreWebView2, appearance, p.Time);
        browser.Settle();
        using var bridge = made.Result;

        (browser.HoldsAnswers, browser.TakesFocused) = (true, false);
        var older = bridge.OpenAsync(appearance);
        browser.RunScripts();
        browser.TakesFocused = true;
        var newer = bridge.OpenAsync(appearance);
        browser.HoldsAnswers = false;
        browser.Settle();
        Assert.Equal((false, true), (older.Result, newer.Result));

        var shown = bridge.IsShownAsync();
        browser.Settle();
        Assert.True(shown.Result);
    });

    /// <summary>
    /// Anything that can happen, in any order, with everything that can be late being late. At every moment all
    /// parts of the window agree, and once things have come to rest there are only two ends.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void In_any_order_it_ends_Focused_with_both_or_Standard_with_nothing_left(int seed) => Run(p =>
    {
        var chance = new Random(seed);
        var happened = new List<string>();
        var ends = new Dictionary<PopoutPresentation, int> { [Standard] = 0, [Focused] = 0 };
        var b = p.Browser;
        (string Name, Action Do)[] all =
        [
            ("press", () => PopoutView.Press(p.Window)),
            ("press in the page", () => { if (b.HasOverlay) b.PostPress(PlayerFirstSurfaceProtocol.ActionTogglePresentation); }),
            ("a profile, Focused", () => p.Window.RetargetInPlace(SecondTarget, topmost: chance.Next(2) == 0, bounds: null, Focused)),
            ("a profile, Standard", () => p.Window.RetargetInPlace(SecondTarget, topmost: false, bounds: null, Standard)),
            ("navigation", () => b.Start(b.NotStarted ?? (chance.Next(2) == 0 ? First : Second))),
            ("an older one ends", () => b.FinishOlder()),
            ("content", () => { if (b.IsWaitingForPage) b.ShowContent(); }),
            ("loaded", () => { if (b.IsLoading && !b.IsWaitingForPage) b.Finish(); }),
            ("nothing came", () => { if (b.IsWaitingForPage) b.Finish(succeeded: false); }),
            ("an error page", () => { if (b.IsWaitingForPage) { b.ShowContent(errorPage: true); b.Finish(succeeded: false); } }),
            ("the page crashes", () => { b.CrashesInSilence = chance.Next(2) == 0; if (!b.IsWaitingForPage) b.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited); }),
            ("the page hangs", () => b.Hang()),
            ("to another video", () => { if (!b.IsLoading) b.MoveTo(chance.Next(2) == 0 ? First : Second); }),
            ("to a channel", () => { if (!b.IsLoading) b.MoveTo(Channel); }),
            ("the buttons go", () => { b.DropOverlay(says: chance.Next(2) == 0); b.ShowsFocused = true; }),
            ("busy", () => b.IsBusy = !b.IsBusy),
            ("answers late", () => b.HoldsAnswers = !b.HoldsAnswers),
            ("words late", () => b.HoldsMessages = !b.HoldsMessages),
            ("drag refused", () => b.TakesDrag = !b.TakesDrag),
            ("script refused", () => b.TakesFocused = !b.TakesFocused),
            ("buttons refused", () => b.ShowsFocused = !b.ShowsFocused),
            ("the page runs", () => b.RunScripts()),
            ("PiPlay hears", () => b.Deliver()),
            ("a moment", () => b.Settle()),
            ("a second", () => p.After(1_000)),
            ("six seconds", () => p.After(6_000)),
        ];
        try
        {
            for (var round = 0; round < 60; round++)
            {
                for (var step = chance.Next(2, 9); step > 0; step--)
                {
                    var (name, act) = all[chance.Next(all.Length)];
                    happened.Add(name);
                    act();
                    p.Says(p.Window.Presentation, p.Line, barStandsIn: p.HasBar);
                    Assert.True(p.HasBar || !b.IsWaitingForPage, "The page takes its buttons with it.");
                    Assert.False(p.Window.Presentation == Focused && p.Line is DoesNotWork or NotOnThisPage, "A line about the other view.");
                }

                happened.Add("| rest");
                (b.IsBusy, b.HoldsAnswers, b.HoldsMessages) = (false, false, false);
                b.Settle();
                if (b.NotStarted is not null) b.Start(b.NotStarted);
                if (b.IsWaitingForPage) b.ShowContent();
                if (b.IsLoading) b.Finish();
                // Five for an answer that was lost, five to open it, ten for a line that passes by itself, and a little.
                p.After(23_000);
                p.EndsIn(p.Window.Presentation, p.Line);
                Assert.True(p.Line is null || p.LineAnswer == "Reload" && p.Window.Presentation == Standard, "What is left to say is that there is no page.");

                // And from there a press can open it, whatever went before.
                happened.Add("| a page that can");
                (b.TakesDrag, b.TakesFocused, b.ShowsFocused) = (true, true, true);
                if (p.Window.Presentation == Focused) { p.EndsIn(Focused); ends[Focused]++; continue; }
                ends[Standard]++;
                if (p.LineAnswer == "Reload") { p.PressOnLine(); b.Load(); }
                if (b.Address == Channel) b.MoveTo(First);
                if (p.Window.Presentation == Standard) p.Press();
                p.EndsIn(Focused);
                if (chance.Next(2) == 0) { LeaveInPage(p); p.EndsIn(Standard); }
            }
        }
        catch (Exception ex) { throw new Xunit.Sdk.XunitException($"seed {seed}: {string.Join(", ", happened.TakeLast(40))}\n{ex}"); }
        Assert.All(ends.Values, times => Assert.True(times > 5, $"Both ends come up: {string.Join(", ", ends)}"));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_buttons_wait_for_the_answer_of_the_drag_script(bool takes) => Run(p =>
    {
        (p.Browser.TakesDrag, p.Browser.HoldsAnswers) = (takes, true);
        p.Browser.Load();
        p.Press();
        Assert.Equal(["drag"], p.Browser.Asked);

        p.Browser.HoldsAnswers = false;
        p.Browser.Settle();
        Assert.Equal(takes ? ["drag", "open"] : ["drag"], p.Browser.Asked);
        p.EndsIn(takes ? Focused : Standard, takes ? null : DoesNotWork);
    }, loaded: false);

    [Fact]
    public void In_Standard_view_too_the_window_moves_by_its_video() => Run(p =>
    {
        p.EndsIn(Standard);
        Assert.True(p.Browser.CanDrag);
        p.Browser.Load(Second);
        Assert.True(p.Browser.CanDrag);
        p.Browser.MoveTo(First);
        Assert.Equal(["drag", "drag"], p.Browser.Asked);   // once for every page that was loaded
    });

    // --- From page to page ---

    [Fact]
    public void A_Popout_that_opens_Focused_says_so_once_it_is() => Run(p =>
    {
        p.EndsIn(Standard);
        p.Browser.Start();
        p.After(10_000);
        p.Browser.ShowContent();
        p.After(10_000);
        p.EndsIn(Standard);
        p.Browser.Finish();
        p.EndsIn(Focused);
        Assert.Equal([Focused], p.Told);
    }, asked: Focused, loaded: false);

    [Fact]
    public void A_page_whose_load_does_not_end_opens_it_all_the_same() => Run(p =>
    {
        p.Browser.Start();
        p.Browser.ShowContent();
        p.Press();
        p.After(14_000);
        p.EndsIn(Standard);
        p.After(1_000);
        p.EndsIn(Focused);

        p.Browser.Finish();
        p.EndsIn(Focused);
        Assert.Equal([Focused], p.Told);
        Assert.Single(p.Browser.Asked, "open");   // it was there already
    });

    [Fact]
    public void A_press_while_the_page_loads_counts_once_it_has_loaded() => Run(p =>
    {
        p.Browser.Start(Second);
        p.Press();
        p.Says(Standard);
        p.Browser.ShowContent();
        p.Says(Standard);
        p.Browser.Finish();
        p.EndsIn(Focused);
        Assert.Equal([Focused], p.Told);
    });

    [Fact]
    public void From_video_to_video_nothing_flickers() => Run(p =>
    {
        p.Press();
        p.Told.Clear();

        p.Browser.Start(Second);
        p.Says(Focused, barStandsIn: true);   // the page takes its buttons with it, so the window brings its own
        p.Browser.ShowContent();
        p.After(14_000);
        p.Says(Focused, barStandsIn: true);
        p.Browser.IsBusy = true;
        p.Browser.Finish();
        p.After(4_000);
        p.Says(Focused, barStandsIn: true);
        p.Browser.IsBusy = false;
        p.Browser.Settle();
        p.EndsIn(Focused);
        Assert.Empty(p.Told);
    });

    [Fact]
    public void From_video_to_video_inside_YouTube_nothing_changes_at_all() => Run(p =>
    {
        p.Press();
        p.Told.Clear();
        p.Browser.Asked.Clear();
        p.Browser.IsBusy = true;       // whatever the window asks of the page now stays open
        p.Browser.MoveTo(Second);
        p.Says(Focused);
        p.Browser.IsBusy = false;
        p.Browser.Settle();
        p.EndsIn(Focused);
        Assert.Empty(p.Told);
        Assert.Empty(p.Browser.Asked);
    });

    [Fact]
    public void A_next_page_that_cannot_open_it_ends_in_Standard() => Run(p =>
    {
        p.Press();
        p.Browser.TakesFocused = false;
        p.Browser.Load(Second);
        p.EndsIn(Standard, DoesNotWork);
        Assert.Equal([Focused, Standard], p.Told);

        p.Browser.TakesFocused = true;
        p.Browser.Load(First);   // and the one after that tries again by itself
        p.EndsIn(Focused);
    });

    [Fact]
    public void Leaving_it_while_the_next_page_loads_stays_left() => Run(p =>
    {
        p.Press();
        p.Browser.Start(Second);
        p.Press();
        p.Says(Standard);
        p.Browser.ShowContent();
        p.Browser.Finish();
        p.EndsIn(Standard);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_navigation_that_comes_to_nothing_leaves_the_view_of_the_page_that_stays(bool leaves) => Run(p =>
    {
        p.Press();
        p.Browser.Start(Second);
        if (leaves) p.Press();
        p.Browser.Finish(succeeded: false);   // YouTube had nothing to show, and the page before is still there
        p.EndsIn(leaves ? Standard : Focused);
        Assert.Equal(leaves ? [Focused, Standard] : [Focused], p.Told);
    });

    [Fact]
    public void A_channel_page_is_told_and_the_next_video_opens_it_without_a_page_load() => Run(p =>
    {
        p.Press();
        p.Browser.MoveTo(Channel);
        p.EndsIn(Standard, NotOnThisPage);
        Assert.Null(p.LineAnswer);

        p.After(10_000);
        p.EndsIn(Standard);
        p.Press();
        p.EndsIn(Standard, NotOnThisPage);   // pressing there tells it again

        p.Browser.MoveTo(Second);
        p.EndsIn(Focused);
        Assert.Equal([Focused, Standard, Focused], p.Told);
    });

    [Fact]
    public void An_address_that_only_grows_a_time_is_not_another_try() => Run(p =>
    {
        p.Press();
        p.Browser.TakesFocused = true;
        p.Browser.MoveTo(First + "&t=40s");
        p.EndsIn(Standard, DoesNotWork);
        Assert.Equal(["drag", "open", "withdraw"], p.Browser.Asked);
    }, page: browser => browser.TakesFocused = false);

    // --- Later ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_page_that_loses_the_buttons_is_Standard_at_once_and_told_when_they_stay_away(bool says) => Run(p =>
    {
        p.Press();
        p.Browser.DropOverlay(says);
        if (!says) p.After(1_000);   // the window asks every second
        p.EndsIn(Standard);
        p.After(PopoutViewState.PatienceMs);
        p.EndsIn(Standard, DoesNotWork);
        Assert.Equal([Focused, Standard], p.Told);

        p.Browser.RestoreOverlay();   // too late: the bar has taken over
        p.After(1_000);
        p.EndsIn(Standard, DoesNotWork);
    });

    [Fact]
    public void A_page_that_brings_the_buttons_back_has_the_view_back() => Run(p =>
    {
        p.Press();
        p.Browser.DropOverlay(says: true);
        p.After(2_000);
        p.Browser.RestoreOverlay();
        p.EndsIn(Focused);
        p.After(20_000);
        p.EndsIn(Focused);
        Assert.Equal([Focused, Standard, Focused], p.Told);
    });

    [Fact]
    public void A_page_that_stops_answering_gets_the_bar_back() => Run(p =>
    {
        p.Press();
        p.Browser.IsBusy = true;
        p.After(5_000);
        p.Says(Focused);     // it may just be busy
        p.After(1_000);
        p.Says(Standard);
        p.After(PopoutViewState.PatienceMs);
        p.Says(Standard, DoesNotWork);
        p.Browser.Hang();
        p.Says(Standard, "The page does not respond.");   // the browser has noticed as well, and that says more

        p.Browser.IsBusy = false;
        p.After(1_000);
        p.EndsIn(Standard, DoesNotWork);

        p.Browser.Hang();
        p.After(10_000);
        p.Browser.IsBusy = false;
        p.Browser.Settle();
        p.EndsIn(Standard);   // the time of that line went on behind the other one
    });

    [Fact]
    public void A_browser_that_goes_away_gives_the_bar_back() => Run(p =>
    {
        p.Press();
        p.Browser.IsDead = true;
        p.After(1_000);
        p.Says(Standard);
        p.After(PopoutViewState.PatienceMs);
        p.Says(Standard, DoesNotWork);
        p.Press();
        p.Says(Standard, DoesNotWork);
        p.Browser.IsDead = false;
    });

    // --- A profile in an open Popout ---

    [Fact]
    public void A_profile_that_wants_Focused_gets_it_on_its_own_page() => Run(p =>
    {
        p.Window.RetargetInPlace(SecondTarget, topmost: true, bounds: null, Focused);
        p.Browser.Settle();
        p.EndsIn(Standard);                 // not on the page it leaves
        Assert.Equal([Standard], p.Told);   // the Pin

        p.Browser.Load();
        p.EndsIn(Focused);
        Assert.Equal([Standard, Focused], p.Told);
    });

    [Fact]
    public void A_profile_that_wants_Focused_tells_nothing_about_the_page_it_leaves() => Run(p =>
    {
        p.Browser.MoveTo(Channel);
        p.Window.RetargetInPlace(SecondTarget, topmost: false, bounds: null, Focused);
        p.EndsIn(Standard);
        p.Browser.Load();
        p.EndsIn(Focused);
    });

    [Fact]
    public void A_profile_that_wants_Focused_keeps_the_wish_when_its_page_refuses() => Run(p =>
    {
        p.Window.RetargetInPlace(SecondTarget, topmost: false, bounds: null, Focused);
        p.Browser.Load();
        p.EndsIn(Standard, DoesNotWork);
        Assert.Equal(Focused, p.Window.AskedViewForTests);

        p.Browser.TakesFocused = true;
        p.Browser.Load(First);
        p.EndsIn(Focused);
    }, page: browser => browser.TakesFocused = false);

    [Fact]
    public void A_profile_that_wants_Standard_has_it_at_once_and_as_one_change() => Run(p =>
    {
        p.Press();
        p.Told.Clear();
        p.Window.RetargetInPlace(SecondTarget, topmost: true, bounds: null, Standard);
        p.Says(Standard);
        Assert.Equal([Standard], p.Told);
        p.Browser.Settle();
        p.EndsIn(Standard);
        p.Browser.Load();
        p.EndsIn(Standard);
        Assert.Equal([Standard], p.Told);
    });

    /// <summary>The view in a profile is a choice of its own, made in Edit profile. What the Popout shows is not one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Saving_a_profile_takes_no_view_from_the_Popout(bool opens) => Run(p =>
    {
        p.Press();
        p.EndsIn(opens ? Focused : Standard, opens ? null : DoesNotWork);

        p.Main.AskSaveProfile = (_, _) => new SaveProfileChoice(false, "New", "#2CAECF", ColorPicked: false, RememberWindow: true);
        void Saves(string page, string? view)
        {
            UiInput.Click((Button)p.Main.FindName("SaveProfileButton"));
            var saved = Assert.Single(p.Settings.Profiles);
            Assert.Equal((page, view, (bool?)false), (saved.Url, saved.Presentation, saved.Topmost));   // it did take the Pin
        }
        Saves(First, view: null);

        foreach (var (view, next) in new[] { ("focused", Second), ("standard", First) })
        {
            p.Settings.Profiles[0].Presentation = view;
            p.Browser.MoveTo(next);   // a page that is not saved: the star puts it into the profile of that name
            Saves(next, view);
        }
    }, page: browser => browser.TakesFocused = opens);

    [Fact]
    public void A_playlist_profile_follows_the_video_picked_while_the_first_row_is_pending() => Run(p =>
    {
        const string list = "&list=PLtest0123456789";
        Assert.True(YouTubeUrlHelper.TryParse("https://www.youtube.com/playlist?list=PLtest0123456789", out var target));
        p.Window.RetargetInPlace(target, topmost: false, bounds: null, Focused);
        p.Browser.FirstOfPlaylist = First + list;
        p.Browser.HoldsAnswers = true;
        p.Browser.Load();
        p.Browser.MoveTo(Second + list);
        p.Browser.HoldsAnswers = false;
        p.Browser.Settle();
        Assert.Null(p.Browser.NotStarted);   // a late answer cannot replace the choice
        p.EndsIn(Focused);
        p.Browser.Load(First);
        p.EndsIn(Focused);
    });

    [Theory]
    [InlineData(Standard, false)]
    [InlineData(Focused, false)]
    [InlineData(Focused, true)]
    public void A_choice_before_the_list_finishes_loading_keeps_the_view_and_drag(PopoutPresentation view, bool overdue) => Run(p =>
    {
        Assert.True(YouTubeUrlHelper.TryParse("https://www.youtube.com/playlist?list=PLtest0123456789", out var target));
        p.Window.RetargetInPlace(target, topmost: false, bounds: null, view);
        p.Browser.Start();
        p.Browser.ShowContent();
        if (overdue) p.After(15_000);
        p.Browser.MoveTo(Second + "&list=PLtest0123456789");
        if (!overdue) p.Browser.Finish();
        p.EndsIn(view);
        Assert.True(p.Browser.CanDrag);
        if (view == Standard) p.Press();
        p.EndsIn(Focused);
    });

    [Fact]
    public void The_list_redirects_to_sign_in_then_returns_to_its_first_video() => Run(p =>
    {
        const string list = "https://www.youtube.com/playlist?list=PLtest0123456789";
        Assert.True(p.Window.TryRetargetForNewWindow(list));
        p.Browser.Start();
        p.Browser.Redirect("https://accounts.google.com/ServiceLogin?service=youtube");
        p.Browser.ShowContent();
        p.Browser.Finish();
        p.EndsIn(Standard, NotOnThisPage);

        p.Browser.FirstOfPlaylist = Second + "&list=PLtest0123456789";
        p.Browser.Load(list);
        p.Until(() => p.Browser.NotStarted == p.Browser.FirstOfPlaylist);
        p.Browser.Load();
        p.EndsIn(Focused);
    }, asked: Focused);

    [Fact]
    public void A_playlist_profile_shows_its_view_on_its_first_video() => Run(p =>
    {
        const string list = "&list=PLtest0123456789";
        p.Browser.FirstOfPlaylist = Second + list;
        Assert.True(YouTubeUrlHelper.TryParse("https://www.youtube.com/playlist?list=PLtest0123456789", out var target));
        p.Window.RetargetInPlace(target, topmost: false, bounds: null, Focused);
        p.Browser.Start();
        p.Browser.ShowContent();
        p.After(20_000);
        p.EndsIn(Standard);
        p.Browser.Finish();
        p.Until(() => p.Browser.NotStarted == Second + list);
        p.EndsIn(Standard);                // on the list's own page nothing is tried or told
        p.Browser.Load();
        p.EndsIn(Focused);
        Assert.Equal([Focused], p.Told);
    });

    [Fact]
    public void The_star_and_the_Pin_are_right_in_the_view_that_comes_up() => Run(p =>
    {
        p.Window.ShowPageSaved(true);
        p.Named<ToggleButton>("PinToggle").IsChecked = true;
        p.Press();
        p.EndsIn(Focused);
        Assert.Equal((true, true), p.Browser.StarAndPin);

        p.Browser.PressInPage(PlayerFirstSurfaceProtocol.ActionPinToggle);
        p.Window.ShowPageSaved(false);
        p.Browser.Settle();
        p.EndsIn(Focused);
        Assert.Equal((false, false), p.Browser.StarAndPin);

        LeaveInPage(p);
        Assert.Null(p.Named<Button>("SaveProfileButton").Tag);
        Assert.False(p.Named<ToggleButton>("PinToggle").IsChecked);

        // A profile brings its own Pin along.
        p.Window.RetargetInPlace(SecondTarget, topmost: true, bounds: null, Focused);
        p.Browser.Load();
        p.EndsIn(Focused);
        Assert.Equal((false, true), p.Browser.StarAndPin);
    });
}
