using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using PiPlay.Services;
using static PiPlay.Tests.StandInPopout;

namespace PiPlay.Tests.Ui;

/// <summary>
/// Every way the Popout can fail to play ends in one line of plain words with what the user can do, and
/// Bring video back works from there (spec 15.4).
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class PopoutTroubleTests
{
    private const PopoutPresentation Standard = PopoutPresentation.Standard;
    private const PopoutPresentation Focused = PopoutPresentation.Focused;
    private const string NoBrowser = "The Popout could not start its browser. Bring the video back and pop it out again.";
    private const string DidNotLoad = "This page did not load. Check your connection.";
    private const string IsSlow = "YouTube is taking long to answer.";
    private const string Elsewhere = "https://example.com/elsewhere";

    /// <summary>The line, its button, and that the bar with its own way out stays with it.</summary>
    private static void Tells(StandInPopout p, string line, string? button)
    {
        Assert.Equal((line, button), (p.Line, p.LineAnswer));
        p.Window.HideControlsForTests();
        p.Window.CompleteHideFadeForTests();
        Assert.True(p.HasBar);
        Assert.True(p.Window.IsChromeStripHitTestVisibleForTests);
        p.Says(Standard, line);
    }

    /// <summary>Both ways back, neither held up by a page that cannot answer.</summary>
    private static void ComesBackAtOnce(StandInPopout p, bool byLine = false)
    {
        var returned = 0;
        p.Window.PlayerClosed += (_, _) => returned++;
        if (byLine) UiInput.Click(p.LineButton);
        else
        {
            var state = p.Window.CaptureReturnStateNowAsync();
            Assert.True(state.IsCompleted, "Nothing is asked of a page that does not answer.");
            p.Window.Close();
        }
        Assert.Equal((1, true), (returned, p.Window.IsClosedForTests));
    }

    private static List<string> SentToBrowser(Action test)
    {
        var (sent, start) = (new List<string>(), ExternalLinks.Start);
        ExternalLinks.Start = sent.Add;
        try { test(); }
        finally { ExternalLinks.Start = start; }
        return sent;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_browser_that_does_not_start(bool saysSo) => StaTestThread.Invoke(() =>
    {
        var never = new TaskCompletionSource();
        var p = new StandInPopout(loaded: false, start: () => saysSo
            ? Task.FromException(new InvalidOperationException("The group or resource is not in the correct state.")) : never.Task);
        if (!saysSo)
        {
            p.After(14_000);
            Assert.Null(p.Line);
            p.After(1_000);
        }
        Tells(p, NoBrowser, "Bring video back");
        Assert.Equal(!saysSo, p.Window.IsWatchingForTests);   // one that has said no does not come any more
        ComesBackAtOnce(p, byLine: true);
        p.Close();
    });

    [Fact]
    public void A_browser_that_starts_after_all_goes_on_by_itself() => StaTestThread.Invoke(() =>
    {
        var late = new TaskCompletionSource();
        StandInPopout p = null!;
        p = new StandInPopout(loaded: false, start: () => late.Task);
        p.After(15_000);
        Assert.Equal(NoBrowser, p.Line);

        p.Browser.OpenIn(p.Named<Microsoft.Web.WebView2.Wpf.WebView2>("Player"));
        late.SetResult();
        p.Browser.Settle();
        Assert.Equal([First], p.Browser.Visited);
        p.Browser.Load();
        p.EndsIn(Standard);
        p.Close();
    });

    [Fact]
    public void A_page_that_does_not_load() => Run(p =>
    {
        p.Browser.Start();
        p.Browser.ShowContent(errorPage: true);
        p.Browser.Finish(succeeded: false);
        Tells(p, DidNotLoad, "Reload");
        p.After(60_000);
        Tells(p, DidNotLoad, "Reload");   // it stays for as long as it is true

        p.PressOnLine();
        Assert.Equal([First, First], p.Browser.Visited);
        p.Browser.Load();
        p.EndsIn(Standard);
    }, loaded: false);

    [Fact]
    public void A_page_that_does_not_load_with_a_video_there_before() => Run(p =>
    {
        p.Press();
        p.Browser.Start(Second);
        p.Browser.ShowContent(errorPage: true);
        p.Browser.Finish(succeeded: false);
        Tells(p, DidNotLoad, "Reload");

        p.PressOnLine();
        Assert.Equal(Second, p.Browser.Visited[^1]);
        p.Browser.Load();
        p.EndsIn(Focused);   // the wish has outlived it
    });

    [Fact]
    public void YouTube_that_does_not_answer() => Run(p =>
    {
        p.Press();
        p.Browser.Start(Second);
        p.After(14_000);
        p.Says(Focused, barStandsIn: true);
        p.After(1_000);
        Tells(p, IsSlow, "Reload");

        p.PressOnLine();
        Assert.Equal(Second, p.Browser.Visited[^1]);   // the one that did not come, not the one that is still there
        p.Browser.Start(Second);
        Assert.Null(p.Line);   // a new try has its own time
        p.After(14_000);
        Assert.Null(p.Line);
        p.After(1_000);
        Tells(p, IsSlow, "Reload");

        // The page before is still there. When it hangs too, that is the better advice.
        p.Browser.Hang();
        Tells(p, "The page does not respond.", "Bring video back");
        p.Browser.IsBusy = false;

        p.Browser.ShowContent();   // and then it comes after all
        Assert.Null(p.Line);
        p.Browser.Finish();
        p.EndsIn(Focused);
    });

    [Fact]
    public void A_profile_navigation_that_never_starts_offers_a_reload() => Run(p =>
    {
        Assert.True(YouTubeUrlHelper.TryParse(Second, out var target));
        p.Window.RetargetInPlace(target, topmost: false, bounds: null, Focused);
        p.After(14_000);
        Assert.Null(p.Line);
        p.After(1_000);
        Tells(p, IsSlow, "Reload");
        p.PressOnLine();
        p.Browser.Load();
        p.EndsIn(Focused);
    }, asked: Focused);

    [Fact]
    public void An_automatic_reload_that_never_starts_offers_a_retry() => Run(p =>
    {
        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        p.After(15_000);
        Tells(p, IsSlow, "Reload");
        p.PressOnLine();
        p.Browser.Load();
        p.EndsIn(Standard);
    });

    [Fact]
    public void YouTube_that_does_not_answer_is_told_although_an_older_page_still_came() => Run(p =>
    {
        p.Browser.Start(First);
        p.Browser.Start(Second);
        p.Browser.ShowOlderContent(First);
        p.Browser.FinishOlder();
        p.After(15_000);
        Tells(p, IsSlow, "Reload");
    });

    [Theory]
    [InlineData("is the first and has not come yet")]
    [InlineData("is overdue")]
    [InlineData("hangs")]
    public void Bringing_the_video_back_does_not_wait_for_a_page_that_cannot_answer(string page) => Run(p =>
    {
        p.Browser.Start(First);
        if (!page.Contains("first"))
        {
            p.Browser.ShowContent();
            p.Browser.Finish();
        }
        if (page == "is overdue") { p.Browser.Start(Second); p.After(15_000); }
        if (page == "hangs") p.Browser.Hang();
        Assert.Equal(!page.Contains("first"), p.Line is not null);
        ComesBackAtOnce(p);
    }, loaded: false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bringing_the_video_back_asks_a_page_that_is_there_and_does_not_wait_long(bool answers) => Run(p =>
    {
        p.Browser.HoldsAnswers = true;
        var state = p.Window.CaptureReturnStateNowAsync();
        p.After(1_900);
        Assert.False(state.IsCompleted);
        if (answers)
        {
            p.Browser.HoldsAnswers = false;
            p.Until(() => state.IsCompleted);
            return;
        }
        p.After(100);
        Assert.True(state.IsCompleted);
        p.Browser.HoldsAnswers = false;
    });

    [Fact]
    public void A_first_page_that_makes_way_for_another_has_not_failed() => Run(p =>
    {
        p.Browser.Start();
        p.Window.TryRetargetForNewWindow(Second);
        p.Browser.Finish(succeeded: false);   // the browser ends the older navigation before it starts the newer one
        Assert.Null(p.Line);
        p.Browser.Load();
        p.EndsIn(Standard);
        p.Browser.FinishOlder();              // or after
        p.EndsIn(Standard);
    }, loaded: false);

    [Fact]
    public void A_page_that_crashes_while_it_loads_is_told_as_a_crash() => Run(p =>
    {
        p.Browser.Start(Second);
        p.Browser.ShowContent();
        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        p.Browser.Finish(succeeded: false);   // of the page that crashed
        Assert.Equal("The page stopped working. PiPlay loaded it again.", p.Line);
        Assert.Equal(Second, p.Browser.NotStarted);

        p.Browser.Start();
        p.Browser.ShowContent();
        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        p.Browser.Finish(succeeded: false);
        p.After(20_000);
        Tells(p, "The page stopped working.", "Reload");
        Assert.DoesNotContain("open", p.Browser.Asked);
    }, asked: Focused, loaded: false);

    [Fact]
    public void YouTube_that_sends_the_first_page_elsewhere() => Run(p =>
    {
        var sent = SentToBrowser(() =>
        {
            p.Browser.Start();
            Assert.False(p.Browser.Redirect(Elsewhere));
            p.Browser.Finish(succeeded: false);
        });
        Assert.Equal([Elsewhere], sent);
        Tells(p, "YouTube sent this page to your browser.", "Bring video back");
        ComesBackAtOnce(p, byLine: true);
    }, loaded: false);

    [Fact]
    public void YouTube_that_sends_the_next_page_elsewhere_leaves_the_video_playing() => Run(p =>
    {
        p.Press();
        SentToBrowser(() =>
        {
            p.Browser.Start(Second);
            p.Browser.Redirect(Elsewhere);
            p.Browser.Finish(succeeded: false);
        });
        p.EndsIn(Focused);
        Assert.Equal(First, p.Window.CurrentUrlForTests);
        Assert.True(p.Window.IsSyncTimerRunningForTests);   // and PiPlay still follows where it is
    });

    [Fact]
    public void YouTubes_own_error_page_speaks_for_itself() => Run(p =>
    {
        p.Browser.Start();
        p.Browser.ShowContent();
        p.Browser.Finish(succeeded: false);   // the server said 500, with a page
        p.EndsIn(Standard);
    }, loaded: false);

    [Theory]
    [InlineData("https://example.com/elsewhere", true, true, null)]
    [InlineData("https://example.com/elsewhere", true, false, "PiPlay cannot open this link.")]
    [InlineData("https://example.com/elsewhere", false, false, null)]   // the page tried it, nobody pressed
    [InlineData("mailto:someone@example.com", true, true, "PiPlay cannot open this link.")]
    public void A_link_that_leaves_YouTube(string address, bool pressed, bool opens, string? line) => Run(p =>
    {
        var start = ExternalLinks.Start;
        ExternalLinks.Start = _ => { if (!opens) throw new System.ComponentModel.Win32Exception("No program for it."); };
        try { Assert.False(p.Browser.Start(address, pressed)); }
        finally { ExternalLinks.Start = start; }

        p.EndsIn(Standard, line);
        Assert.Null(p.LineAnswer);
        p.After(10_000);
        p.EndsIn(Standard);
    });

    [Fact]
    public void A_link_that_does_not_open_is_told_before_what_was_wrong_with_the_view() => Run(p =>
    {
        p.Press();
        p.EndsIn(Standard, "The Focused view does not work right now.");
        p.Browser.Start("mailto:someone@example.com", pressed: true);
        p.EndsIn(Standard, "PiPlay cannot open this link.");
    }, page: browser => browser.TakesFocused = false);

    [Fact]
    public void A_page_that_crashes_is_loaded_again_once_and_after_that_by_the_user() => Run(p =>
    {
        const string again = "The page stopped working. PiPlay loaded it again.";
        p.Press();
        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        Assert.Equal([First, First], p.Browser.Visited);
        p.Says(Focused, again, barStandsIn: true);
        p.Browser.Load();
        p.EndsIn(Focused, again);
        p.After(10_000);
        p.EndsIn(Focused);

        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        Tells(p, "The page stopped working.", "Reload");
        Assert.Equal(2, p.Browser.Visited.Count);
        p.PressOnLine();
        p.Browser.Load();
        p.EndsIn(Focused);

        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        Tells(p, "The page stopped working.", "Reload");
        ComesBackAtOnce(p);
    });

    [Fact]
    public void A_page_that_crashes_and_cannot_be_loaded_again_is_left_to_the_user() => Run(p =>
    {
        p.Browser.IsDead = true;   // the browser itself is on its way out, and does not take an address any more
        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        Tells(p, "The page stopped working.", "Reload");
        p.Browser.IsDead = false;
        p.PressOnLine();
        p.Browser.Load();
        p.EndsIn(Standard);
    });

    [Fact]
    public void A_page_that_hangs_is_told_until_it_answers_again() => Run(p =>
    {
        const string hangs = "The page does not respond.";
        p.Press();
        p.Browser.Hang();
        p.After(60_000);   // WebView2 has said it once
        Tells(p, hangs, "Bring video back");
        p.Browser.IsBusy = false;
        p.Browser.Settle();
        p.EndsIn(Standard);

        p.Browser.Hang();
        p.Browser.Start(Second);
        Assert.Null(p.Line);   // that was the page before
        p.Browser.Hang();
        Tells(p, hangs, "Bring video back");   // and it still does, before the next one comes
        p.Browser.IsBusy = false;
        p.Browser.ShowContent();
        p.Browser.Finish();
        p.EndsIn(Focused);

        p.Browser.Hang();
        ComesBackAtOnce(p, byLine: true);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_page_that_hangs_until_it_crashes_is_told_as_a_crash(bool inSilence) => Run(p =>
    {
        p.Browser.CrashesInSilence = inSilence;
        p.Browser.Hang();
        p.Browser.Fail(CoreWebView2ProcessFailedKind.RenderProcessExited);
        p.Browser.IsBusy = false;
        Assert.Equal("The page stopped working. PiPlay loaded it again.", p.Line);
        p.Browser.Hang();   // a page that hangs matters more than what was wrong before
        Tells(p, "The page does not respond.", "Bring video back");
        p.Browser.IsBusy = false;
        p.Browser.Load();
        p.EndsIn(Standard, "The page stopped working. PiPlay loaded it again.");   // that is still so, for its ten seconds
        p.After(10_000);
        p.EndsIn(Standard);
    });

    [Fact]
    public void The_keyboard_does_not_stay_on_a_button_that_goes() => Run(p =>
    {
        p.Window.Show();
        p.Browser.Hang();
        Assert.Same(p.LineButton, Keyboard.Focus(p.LineButton));
        p.Browser.IsBusy = false;
        p.Browser.Settle();
        Assert.Null(p.Line);
        Assert.Same(p.Named<UIElement>("PresentationToggle"), Keyboard.FocusedElement);
    });

    [Fact]
    public void A_browser_process_that_ends_closes_the_Popout_and_the_main_window_tells() => Run(p =>
    {
        p.Browser.Fail(CoreWebView2ProcessFailedKind.BrowserProcessExited);
        Assert.True(p.Window.IsClosedForTests);
        Assert.Null(p.Line);
    });

    [Fact]
    public async Task A_screen_reader_reads_the_line_out()
    {
        StandInPopout p = null!;
        var handle = IntPtr.Zero;
        StaTestThread.Invoke(() =>
        {
            p = new StandInPopout();
            p.Window.Show();
            handle = new WindowInteropHelper(p.Window).Handle;
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(p.Named<TextBlock>("PopoutNoticeText")));
        });

        // As another program: through Windows' own UI Automation.
        var window = AutomationElement.FromHandle(handle);
        var heard = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var times = 0;
        AutomationEventHandler listen = (sender, _) =>
        {
            Interlocked.Increment(ref times);
            heard.TrySetResult(((AutomationElement)sender).Current.Name);
        };
        Automation.AddAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, window, TreeScope.Subtree, listen);
        try
        {
            // Windows hands every announcement over twice, and the second time may come late on a busy machine.
            int WhenQuiet()
            {
                for (var tries = 0; tries < 25; tries++)
                {
                    var before = Volatile.Read(ref times);
                    StaTestThread.Invoke(() => StaTestThread.PumpFor(400));
                    if (before == Volatile.Read(ref times)) return before;
                }
                throw new TimeoutException("The line is read out again and again.");
            }
            StaTestThread.Invoke(() => { p.Browser.Start(Second); p.After(15_000); });
            Assert.Equal(IsSlow, await heard.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            var slow = WhenQuiet();
            StaTestThread.Invoke(() => p.After(5_000));
            Assert.InRange(WhenQuiet() - slow, 0, 1);   // it still is so, and that is no news
            StaTestThread.Invoke(p.Browser.Hang);
            var hangs = WhenQuiet();
            Assert.True(hangs > slow);
            StaTestThread.Invoke(p.Browser.Hang);   // WebView2 may repeat its report
            Assert.InRange(WhenQuiet() - hangs, 0, 1);
        }
        finally
        {
            Automation.RemoveAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, window, listen);
            StaTestThread.Invoke(p.Close);
        }
    }
}
