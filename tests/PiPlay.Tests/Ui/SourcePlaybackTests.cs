using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// What PiPlay does to the page in the main window while a video goes to the Popout and comes back
/// (spec 13 and 14). The page is a stand-in, the main window is out of sight, and the Popout never shows.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SourcePlaybackTests : IDisposable
{
    private const string A = "AAAAAAAAAAA";
    private const string B = "BBBBBBBBBBB";

    /// <summary>The main window with a video in it, playing.</summary>
    internal sealed class Source
    {
        private readonly StandInPage _browser = new();

        public Source(string? address = null, string inPlayer = A, int at = 60)
        {
            // A video that comes back shows a hidden main window, and that one starts its browser first.
            (Window.Left, Window.Top) = (-30000, -30000);
            Window.Show();
            Window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

            App.SharedWebViewEnvironment.EnvironmentForTests =
                (CoreWebView2Environment)RuntimeHelpers.GetUninitializedObject(typeof(CoreWebView2Environment));
            _browser.OpenIn(Window.Browser);
            _browser.Answer = Answer;
            _browser.Opens = uri =>
            {
                Opened = uri;
                if (LoadsSlowly) return;
                StartsLoading(A);
                HasLoaded();
            };
            Window.AttachSourceCoreHandlers(Window.Browser.CoreWebView2);
            Window.SetBrowserReadyForTests(true);
            Window.ShowPopout = popout => Popout = popout;
            Window.SayNotPoppedOut = (_, why) => Said.Add(why);
            Page = new YouTubePage(address ?? Watch(A), inPlayer, at);
            PageIsNow(address ?? Watch(A));
        }

        public MainWindow Window { get; } = new(new AppSettings())
        {
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
            LateSeekInterval = TimeSpan.FromMilliseconds(15),
        };

        public YouTubePage Page { get; }
        public PlayerWindow? Popout { get; private set; }
        public List<string> Said { get; } = [];

        /// <summary>The line above the page, if there is one.</summary>
        public string? Notice => ((FrameworkElement)Window.FindName("SourceNotice")).Visibility == Visibility.Visible
            ? ((TextBlock)Window.FindName("SourceNoticeText")).Text : null;
        public bool Muted => _browser.Muted;

        /// <summary>The page shows another address. The browser tells the main window.</summary>
        public void PageIsNow(string address, string? because = null)
        {
            if (because is not null) Page.Does(because);
            _browser.Address = address;
            _browser.SourceChanged();
        }

        /// <summary>The address that PiPlay opened last. Loading it takes time when the test says so.</summary>
        public string? Opened { get; private set; }
        public bool LoadsSlowly { get; init; }

        /// <summary>The opened page is there, and its video plays from the second in its address on.</summary>
        public void StartsLoading(string video)
        {
            _browser.NavigationStarting(Opened!);
            PageIsNow(Opened!);
            Begins(video, StartIn(Opened!));
        }

        /// <summary>The page loads itself anew, before the last of it had loaded.</summary>
        public void StartsLoadingAgain(string video, int at) => Begins(video, $"{at}");

        private void Begins(string video, string at)
        {
            Page.Does($"(page.load('{Opened}', '{video}', {at}), page.hasVideo = false)");
            _browser.ContentLoading();   // the document is still empty
            Page.Does("page.hasVideo = true");
        }

        /// <summary>Everything on the page has loaded, which can be seconds after its video began to play.</summary>
        public void HasLoaded(bool succeeded = true) => _browser.NavigationCompleted(succeeded);

        /// <summary>The script that the page is slow to answer. PiPlay runs one at a time.</summary>
        public Func<string, bool> SlowWith { get; set; } = _ => false;
        public void AnswerNow() => _browser.AnswerNow();

        /// <summary>Happens once, after PiPlay's next look and before it acts on it.</summary>
        public Action? AfterLook { get; set; }

        /// <summary>Happens once, after PiPlay's next write and before it looks again.</summary>
        public Action? AfterWrite { get; set; }

        /// <summary>The scripts that changed something, and whether the browser was silent by then.</summary>
        public List<(string Script, bool Silent)> Ran { get; } = [];

        private string? Answer(string script)
        {
            if (SlowWith(script)) return null;
            var writes = AfterWrite is null ? 0 : Page.Writes.Length;
            var answer = Page.Run(script);
            if (!IsLook(script)) Ran.Add((script, _browser.Muted));
            if (AfterWrite is { } afterwards && Page.Writes.Length > writes)
            {
                AfterWrite = null;
                afterwards();
            }
            if (IsLook(script) && AfterLook is { } then)
            {
                AfterLook = null;
                then();
            }
            return answer;
        }

        public void PopOut()
        {
            Popout = null;
            Assert.True(Window.StartVideoPopoutForTests().IsCompletedSuccessfully);
            Assert.NotNull(Popout);
        }

        public void FailToPopOut()
        {
            Window.ShowPopout = _ => throw new InvalidOperationException("No Popout.");
            Assert.True(Window.StartVideoPopoutForTests().IsCompletedSuccessfully);
            Assert.Single(Said);
            Assert.False(Window.HasPlayerForTests);
        }

        /// <summary>The Popout has played on, and closes.</summary>
        /// <param name="video">Another one than the main window has must be opened there first.</param>
        public void BringBack(int? at, double? rate = 1.5, bool paused = false, string video = A)
        {
            Popout!.ApplyReturnPlaybackState(new PlayerState(at, paused, 635, 0.4, Muted: false, rate)
            {
                DocumentUrl = Watch(video),
                VideoId = video,
                HasPlayed = true,
            }, Watch(video));
            Ran.Clear();
            Popout.Close();
            Assert.False(Window.HasPlayerForTests);
        }

        /// <summary>A video that came back at 200 seconds and 1.5 times the speed, into an ad.</summary>
        public static Source WithAPositionThatWaits(string start = "")
        {
            var source = new Source(Watch(A) + start);
            source.PopOut();
            source.Page.Does("(page.ad(true), page.videoTime = 60)");   // the player knows where the video will start
            source.BringBack(at: 200);
            Assert.Empty(source.Page.Writes);
            Assert.False(source.Page.Paused);
            return source;
        }

        public void AdEnds() => Page.Does("page.ad(false)");

        /// <summary>YouTube has loaded nothing of the video yet, and means to start it at that second.</summary>
        public void Buffers(int start) => Page.Does(
            $"(page.media.readyState = 1, page.media.paused = false, page.media.played.length = 0, page.values.currentTime = 0, page.videoTime = {start})");

        public void Starts(int at) => Page.Does(
            $"(page.media.readyState = 4, page.media.played.length = 1, page.values.currentTime = {at}, page.videoTime = undefined)");

        public void WaitForReturn(int observeMs = 150) =>
            WaitUntil(() => Page.Does("page.window.__piplayWait === undefined") == "true", observeMs);

        public void WaitUntil(Func<bool> ready, int observeMs = 150)
        {
            var deadline = Environment.TickCount64 + 2_000;
            StaTestThread.PumpFor(observeMs);
            while (!ready() && Environment.TickCount64 < deadline) StaTestThread.PumpFor(20);
            Assert.True(ready(), "The page did not finish the expected playback step.");
        }

        public void Expect(double at, double speed) => Assert.Equal((at, speed), (Page.At, Page.Speed));
    }

    internal static bool IsLook(string script) => script.Contains("documentUrl: location.href");
    private static string StartIn(string uri) => uri.Split("t=") is [_, var start] ? start.TrimEnd('s') : "0";

    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";

    [Fact]
    public void The_Source_is_silent_from_before_the_pop_out_until_the_Popout_closes() => StaTestThread.Invoke(() =>
    {
        var source = new Source();

        source.PopOut();

        Assert.Equal($"{Watch(A)}&t=60s", source.Popout!.CurrentUrlForTests);
        Assert.EndsWith(YouTubeDomBridge.SilenceForPopoutScript, source.Ran[^1].Script);
        Assert.True(source.Ran[^1].Silent);
        Assert.True(source.Muted);
        Assert.True(source.Page.Paused);

        source.BringBack(at: 200);

        Assert.False(source.Muted);
        Assert.False(source.Page.Paused);
        source.Expect(200, 1.5);
        Assert.Equal("false", source.Page.Does("page.media.muted"));
    });

    [Fact]
    public void A_page_that_does_not_take_the_sound_at_once_gets_it_later() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.Page.Does("page.hasVideo = false");

        source.BringBack(at: 200);
        Assert.Equal("true", source.Page.Does("page.media.muted"));
        source.Page.Does("page.hasVideo = true");
        StaTestThread.PumpFor(150);

        Assert.Equal("[0.4,false]", source.Page.Does("[page.media.volume, page.media.muted]"));
        source.Expect(200, 1.5);
        Assert.Equal("true", source.Page.Does("page.window.__piplayWait === undefined"));
    });

    [Fact]
    public void A_waiting_volume_never_follows_a_different_video_opened_after_the_look() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.Page.Does("page.hasVideo = false");
        source.BringBack(at: 200);
        source.Page.Does("page.hasVideo = true");
        source.AfterLook = () => source.PageIsNow(Watch(B),
            $"(page.address = '{Watch(B)}', page.setVideo('{B}', 12), page.media.volume = 0.7, page.media.muted = true)");
        StaTestThread.PumpFor(150);

        Assert.Equal("[0.7,true]", source.Page.Does("[page.media.volume, page.media.muted]"));
        source.Expect(12, 1);
    });

    [Fact]
    public void A_wait_that_is_over_writes_nothing_more() => StaTestThread.Invoke(() =>
    {
        var source = new Source { LoadsSlowly = true };
        source.PopOut();
        source.Page.Does("(page.ad(true), page.videoTime = 60)");
        source.BringBack(at: 200);
        source.AdEnds();

        source.AfterLook = () => source.Window.NavigateTo($"{Watch(A)}&t=300s");   // and the page before is still there
        StaTestThread.PumpFor(150);

        Assert.Empty(source.Page.Writes);
    });

    [Fact]
    public void A_video_that_was_paused_in_the_Popout_comes_back_paused() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();

        source.BringBack(at: 200, paused: true);

        Assert.True(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_Popout_that_does_not_open_gives_the_video_back() => StaTestThread.Invoke(() =>
    {
        var source = new Source();

        source.FailToPopOut();

        Assert.False(source.Muted);
        Assert.False(source.Page.Paused);
        Assert.Empty(source.Page.Writes);   // PiPlay had not touched time or speed
    });

    [Fact]
    public void A_video_that_was_just_picked_plays_although_the_one_before_is_paused() => StaTestThread.Invoke(() =>
    {
        var source = new Source(inPlayer: B);   // the player has not followed yet
        source.Page.Does("page.media.paused = true");

        source.PopOut();

        Assert.Equal(Watch(A), source.Popout!.CurrentUrlForTests);   // and not at the time of B
        Assert.True(source.Popout.TakePlayNudge(
            new PlayerState(0, Paused: true, 635, 1, false, 1) { DocumentUrl = Watch(A), VideoId = A }));
    });

    [Fact]
    public void Where_the_address_names_no_video_the_player_does() => StaTestThread.Invoke(() =>
    {
        var source = new Source("https://music.youtube.com/explore", inPlayer: B);

        source.PopOut();

        Assert.Equal($"{Watch(B)}&t=60s", source.Popout!.CurrentUrlForTests);
    });

    [Theory]
    [InlineData(9, "")]
    [InlineData(11, "&t=60s")]
    public void A_player_that_keeps_to_another_name_for_ten_seconds_plays_that_video(int seconds, string start) =>
        StaTestThread.Invoke(() =>
        {
            var source = new Source($"https://music.youtube.com/watch?v={A}", inPlayer: B);
            source.Window.SourceAddressSinceForTests -= seconds * 1000;

            source.PopOut();

            Assert.Equal(Watch(A) + start, source.Popout!.CurrentUrlForTests);
        });

    [Fact]
    public void A_player_with_another_name_for_the_same_video_gets_the_position_too() => StaTestThread.Invoke(() =>
    {
        var source = new Source($"https://music.youtube.com/watch?v={A}", inPlayer: B);
        source.Window.SourceAddressSinceForTests -= 11_000;
        source.PopOut();

        source.BringBack(at: 200);

        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("null")]
    [InlineData("'unknown'")]
    public void An_unknown_player_cannot_supply_a_launch_time_or_speed(string id) => StaTestThread.Invoke(() =>
    {
        var source = new Source(Watch(A) + "&t=9s");
        source.Window.SourceAddressSinceForTests -= 11_000;
        source.Page.Does($"(page.setVideo({id}, 12), page.values.playbackRate = 2)");
        source.PopOut();
        var opened = source.Popout!.CurrentUrlForTests;
        source.Page.Does($"page.setVideo('{A}', 0)");
        source.BringBack(at: 200, rate: null);
        StaTestThread.PumpFor(150);
        source.Expect(200, 1);
        Assert.Equal(Watch(A) + "&t=9s", opened);
    });

    [Theory]
    [InlineData("www")]
    [InlineData("music")]
    public void An_old_address_cannot_make_a_new_player_ID_an_alias(string host) => StaTestThread.Invoke(() =>
    {
        var source = new Source($"https://{host}.youtube.com/watch?v={A}");
        source.Window.SourceAddressSinceForTests -= 11_000;
        source.Page.Does($"page.setVideo('{B}', 12)");

        source.PopOut();

        Assert.Equal(Watch(A), source.Popout!.CurrentUrlForTests);
    });

    [Theory]
    [InlineData("www", "page.setVideo('BBBBBBBBBBB', 12)")]
    [InlineData("music", "page.setVideo('CCCCCCCCCCC', 12)")]
    [InlineData("music", "page.load(page.address, 'BBBBBBBBBBB', 12)")]
    [InlineData("music", "page.setVideo(null, 12)")]
    [InlineData("music", "page.setVideo('unknown', 12)")]
    public void An_old_address_never_authorizes_a_return_to_another_player(string host, string change) => StaTestThread.Invoke(() =>
    {
        var source = new Source($"https://{host}.youtube.com/watch?v={A}", inPlayer: B);
        source.Window.SourceAddressSinceForTests -= 11_000;
        source.PopOut();
        source.Page.Does(change);
        source.BringBack(at: 200, paused: true);
        StaTestThread.PumpFor(100);

        Assert.Empty(source.Page.Writes);
        Assert.False(source.Page.Paused);

        source.Page.Does($"page.setVideo('{A}', 0)");
        StaTestThread.PumpFor(150);
        source.Expect(200, 1.5);
        Assert.True(source.Page.Paused);
    });

    [Fact]
    public void A_position_waits_for_the_end_of_an_ad_and_is_set_once() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        StaTestThread.PumpFor(150);
        Assert.Empty(source.Page.Writes);

        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
        Assert.Null(source.Notice);
        Assert.Equal(2, source.Page.Writes.Length);
        Assert.Equal("true", source.Page.Does("page.window.__piplayWait === undefined"));   // and nothing is left behind
        Assert.Equal("0", source.Page.Does("page.window.listeners.length + page.document.listeners.length"));
    });

    [Fact]
    public void A_new_Popout_takes_the_waiting_position_over() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.PopOut();

        Assert.Equal($"{Watch(A)}&t=200s", source.Popout!.CurrentUrlForTests);
        source.AdEnds();
        StaTestThread.PumpFor(150);
        Assert.Empty(source.Page.Writes);
    });

    [Fact]
    public void A_Popout_that_does_not_open_leaves_the_position_waiting() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.FailToPopOut();
        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_look_that_ends_after_the_pop_out_sets_nothing_any_more() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.SlowWith = script => script.EndsWith(YouTubeDomBridge.SilenceForPopoutScript, StringComparison.Ordinal);
        var launch = source.Window.StartVideoPopoutForTests();
        StaTestThread.PumpFor(150);   // the next look queues behind the launch

        source.SlowWith = IsLook;
        source.AnswerNow();
        StaTestThread.PumpFor(100);
        Assert.True(launch.IsCompletedSuccessfully);
        Assert.NotNull(source.Popout);

        source.SlowWith = _ => false;
        source.AdEnds();
        source.AnswerNow();
        StaTestThread.PumpFor(100);

        Assert.Empty(source.Page.Writes);
    });

    // --- Between a look and the write that rests on it, anything can happen ---

    [Fact]
    public void Another_video_that_loads_while_PiPlay_looks_gets_neither_time_nor_speed() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        source.AfterLook = () => source.PageIsNow(Watch(B), $"(page.address = '{Watch(B)}', page.setVideo('{B}', 12))");
        StaTestThread.PumpFor(150);

        source.Expect(12, 1);
        Assert.Empty(source.Page.Writes);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unrelated_stream_never_gets_the_sound_or_play_on_a_return(bool afterLook) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        void Switch() => source.Page.Does($"(page.setVideo('{B}', 12), page.goesLive(0, 12), page.media.volume = 0.7, page.media.muted = true, page.media.paused = true)");
        if (afterLook) source.AfterLook = Switch; else Switch();

        source.BringBack(at: 200);
        Assert.Equal("[0.7,true,true]", source.Page.Does("[page.media.volume, page.media.muted, page.media.paused]"));
        source.Expect(12, 1);
        Assert.Empty(source.Page.Writes);

        source.Page.Does($"(page.stream = null, page.setVideo('{A}', 60), page.media.muted = true, page.media.paused = true)");
        source.WaitForReturn(150);
        Assert.Equal("[0.4,false,false]", source.Page.Does("[page.media.volume, page.media.muted, page.media.paused]"));
        source.Expect(200, 1.5);
    });

    [Fact]
    public void The_video_before_which_the_player_still_holds_gets_neither_and_the_next_one_does() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.Page.Does($"page.setVideo('{B}', 12)");   // the address names A already

        source.BringBack(at: 200);
        StaTestThread.PumpFor(150);
        source.Expect(12, 1);

        source.Page.Does($"page.setVideo('{A}', 0)");
        StaTestThread.PumpFor(150);
        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("the player", $"page.setVideo('{B}', 12)", 12)]
    [InlineData("the document", $"page.load('https://www.youtube.com/watch?v={A}', '{A}', 0)", 200)]   // it is looked at anew
    [InlineData("a press on the bar", "(page.press(['.ytp-progress-bar-container']), page.values.currentTime = 61)", 61)]
    public void A_write_asks_the_page_again(string changes, string because, int stands) => StaTestThread.Invoke(() =>
    {
        _ = changes;
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();
        source.Ran.Clear();

        source.AfterLook = () => source.Page.Does(because);
        StaTestThread.PumpFor(150);

        Assert.Equal(stands, source.Page.At);
    });

    [Fact]
    public void A_speed_picked_between_the_look_and_the_write_stays() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        source.AfterLook = () => source.Page.Does("page.pickSpeed(2)");
        source.WaitForReturn(150);

        source.Expect(200, 2);
    });

    [Fact]
    public void Another_video_that_loads_as_the_first_one_comes_back_is_not_started() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();

        source.AfterLook = () => source.PageIsNow(Watch(B), $"(page.address = '{Watch(B)}', page.setVideo('{B}', 12), page.media.paused = true)");
        source.BringBack(at: 200);
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
        source.Expect(12, 1);
    });

    // --- What someone does last counts ---

    [Theory]
    [InlineData("the bar", "page.press(['.ytp-progress-bar-container'])")]
    [InlineData("a key", "page.key('5')")]
    [InlineData("a time in the description", "page.press(['a[href]'], { target: { href: '/watch?v=AAAAAAAAAAA&t=300s' } })")]
    public void A_time_picked_while_the_video_buffers_stays(string with, string press) => StaTestThread.Invoke(() =>
    {
        _ = with;
        var source = Source.WithAPositionThatWaits();
        source.Buffers(start: 60);
        source.AdEnds();
        StaTestThread.PumpFor(150);
        Assert.Empty(source.Page.Writes);

        source.Page.Does(press);
        source.Starts(at: 61);   // so near that the numbers alone say nothing
        StaTestThread.PumpFor(150);

        source.Expect(61, 1.5);   // the speed is still the video's
    });

    [Fact]
    public void A_jump_while_the_video_buffers_is_a_pick_however_it_was_made() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.Buffers(start: 60);
        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Buffers(start: 300);   // a keyboard's media key, say
        StaTestThread.PumpFor(150);
        source.Starts(at: 300);
        StaTestThread.PumpFor(150);

        source.Expect(300, 1.5);
    });

    [Fact]
    public void YouTubes_own_start_is_no_pick() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits("&t=60s");
        source.Buffers(start: 60);
        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Starts(at: 60);
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("page.press(['.ytp-progress-bar-container'])")]   // YouTube's bar does nothing during an ad
    [InlineData("page.key('ArrowRight')")]
    [InlineData("page.pickSpeed(2)")]
    [InlineData("page.press(['.ytp-ad-skip-button'])")]
    public void A_press_during_an_ad_leaves_time_and_speed_waiting(string press) => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.Page.Does(press);
        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("page.press(['a[href]'], { target: { href: '/watch?v=BBBBBBBBBBB' } })")]
    [InlineData("page.input('pointerdown', ['.ytp-progress-bar-container'], { isTrusted: false })")]   // a script, not a person
    [InlineData("page.input('keydown', [], { key: '5', isTrusted: false })")]
    [InlineData("page.input('keydown', ['input'], { key: '5' })")]                                     // typing a search
    [InlineData("page.key('f')")]
    [InlineData("page.key('ArrowLeft', { altKey: true })")]                                            // back
    public void A_press_that_picks_no_time_leaves_it_waiting(string press) => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.Buffers(start: 60);
        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Page.Does(press);
        source.Starts(at: 60);
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("page.pickSpeed(2)", 2)]
    [InlineData("page.youTubeSetsSpeed(2)", 1.5)]   // YouTube remembers a speed for the next video
    public void A_speed_that_someone_picks_stays(string how, double speed) => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.Buffers(start: 60);
        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Page.Does(how);
        source.Starts(at: 60);
        StaTestThread.PumpFor(150);

        source.Expect(200, speed);
    });

    [Theory]
    [InlineData("", "&t=0s", false)]           // the page's address then names no start either
    [InlineData("&t=900s", "&t=900s", false)]  // a profile that is opened again
    [InlineData("&t=900s", "&t=900s", true)]
    public void An_address_that_names_a_time_ends_the_wait(string page, string opened, bool asNewWindow) => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits(page);

        if (!asNewWindow) source.Window.NavigateTo(Watch(A) + opened);
        else typeof(MainWindow).GetMethod("Core_NewWindowRequested", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(source.Window, [null, StandIn.Under<CoreWebView2NewWindowRequestedEventArgs>((member, _) => member == "get_uri" ? Watch(A) + opened : null)]);
        StaTestThread.PumpFor(150);

        Assert.Equal(int.Parse(StartIn(opened)), source.Page.At);
        Assert.Empty(source.Page.Writes);
    });

    [Fact]
    public void Opening_the_same_address_again_is_a_reload_and_leaves_the_position_waiting() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.Window.NavigateTo(Watch(A));
        source.WaitForReturn();

        source.Expect(200, 1.5);
    });

    [Fact]
    public void An_address_that_opens_in_the_browser_instead_leaves_the_position_waiting() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.Window.NavigateTo("https://example.org/");   // the page itself stays
        source.PageIsNow(Watch(A), $"(page.load('{Watch(A)}', '{A}', 60))");
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
    });

    // --- Whether it could be written, whether that worked, and where the video stands then ---

    [Theory]
    [InlineData("throws")]
    [InlineData("ignores")]
    public void A_page_that_does_not_take_the_values_is_asked_again(string how) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.Page.Does($"page.refuses = '{how}'");

        source.BringBack(at: 200);
        source.Expect(60, 1);
        source.Page.Does("page.refuses = null");
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("throws")]
    [InlineData("ignores")]
    public void It_is_not_asked_for_ever(string how) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.Page.Does($"page.refuses = '{how}'");

        source.BringBack(at: 200);
        source.WaitForReturn(250);

        Assert.Equal(6, source.Page.Writes.Length);   // three times, both values
        Assert.False(source.Page.Paused);             // the video plays on where it is
        Assert.Equal("PiPlay couldn't take the video back to 3:20, where it was in the Popout.", source.Notice);
    });

    [Theory]
    [InlineData(200, null, "to 3:20,")]
    [InlineData(5, 1.5, "to 0:05,")]
    [InlineData(3723, null, "to 1:02:03,")]
    [InlineData(17_379_081, null, "as it was in the Popout.")]   // a live stream, 201 days after its start
    [InlineData(null, 2.0, "speed back to 2.")]
    [InlineData(null, null, "as it was in the Popout.")]
    public void The_line_above_the_page_says_what_is_missing(int? seconds, double? rate, string says) =>
        Assert.Contains(says, MainWindow.NotAsInThePopout(seconds, rate));

    [Fact]
    public void A_returned_video_whose_page_does_not_load_is_no_silent_failure() => StaTestThread.Invoke(() =>
    {
        var source = new Source { LoadsSlowly = true };
        source.PopOut();
        source.BringBack(at: 75, video: B);
        Assert.Equal(75, source.Window.PendingReturnReplayForTests!.LastKnownSeconds);

        source.HasLoaded(succeeded: false);

        Assert.Null(source.Window.PendingReturnReplayForTests);
        Assert.Equal("PiPlay couldn't take the video back to 1:15, where it was in the Popout.", source.Notice);
    });

    [Fact]
    public void The_button_says_that_the_Popout_is_on_its_way() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        var button = (Button)source.Window.FindName("PopOutButton");
        source.SlowWith = script => script.EndsWith(YouTubeDomBridge.SilenceForPopoutScript, StringComparison.Ordinal);

        _ = source.Window.StartVideoPopoutForTests();

        Assert.Equal(("Popping out...", false), (System.Windows.Automation.AutomationProperties.GetName(button), button.IsEnabled));
        source.SlowWith = _ => false;
        source.AnswerNow();
        StaTestThread.PumpFor(100);
        Assert.Equal("Bring video back", System.Windows.Automation.AutomationProperties.GetName(button));
    });

    [Fact]
    public void A_place_that_YouTube_takes_back_is_set_again() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.BringBack(at: 200);

        source.Page.Does("page.values.currentTime = 60");
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_place_that_the_page_cannot_play_is_the_nearest_one_and_no_failure() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.Page.Does("page.media.seekable.end = () => 150");

        source.BringBack(at: 200);
        StaTestThread.PumpFor(150);

        source.Expect(150, 1.5);
        Assert.Equal([$"{A} currentTime=150", $"{A} playbackRate=1.5"], source.Page.Writes);
        Assert.Null(source.Notice);
    });

    // --- Live streams: every page counts from its own start, and only the player's clock is the same in all ---

    private const int StreamToElement = 17_332_214;   // measured on a stream of 201 days

    [Fact]
    public void A_live_stream_pops_out_at_the_moment_it_shows_and_comes_back_to_the_Popouts() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800)");

        source.PopOut();
        Assert.Equal($"{Watch(A)}&t={StreamToElement + 46800}s", source.Popout!.CurrentUrlForTests);

        source.BringBack(at: StreamToElement + 46800 + 120, rate: 1);   // two minutes later, by the Popout's player
        StaTestThread.PumpFor(150);

        source.Expect(46800 + 120, 1);
        Assert.Equal([$"{A} currentTime={46800 + 120}"], source.Page.Writes);
        Assert.False(source.Page.Paused);
    });

    [Theory]
    [InlineData(999, 1001)]
    [InlineData(1001, 1000)]
    public void A_paused_return_near_the_previous_second_moves_a_live_stream(int at, int wanted) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"(page.goesLive({StreamToElement}, {at}), page.media.paused = true)");
        source.PopOut();
        source.BringBack(at: StreamToElement + wanted, rate: 1, paused: true);
        StaTestThread.PumpFor(150);

        source.Expect(wanted, 1);
        Assert.Equal([$"{A} currentTime={wanted}"], source.Page.Writes);
        Assert.True(source.Page.Paused);
        Assert.Null(source.Notice);
    });

    [Theory]
    [InlineData(3615, 46800)]           // its page had begun hours back (seen with DW News)
    [InlineData(46800, 46800 + 7200)]   // two hours in the Popout, and the page has stood still since
    public void A_live_stream_comes_back_from_farther_than_its_page_reaches(int page, int popout) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, {page})");
        source.PopOut();

        source.BringBack(at: StreamToElement + popout, rate: 1);
        StaTestThread.PumpFor(150);

        source.Expect(popout, 1);
        Assert.Equal([$"{A} seekTo={StreamToElement + popout}"], source.Page.Writes);
    });

    [Fact]
    public void A_live_stream_that_stands_at_its_old_end_waits_until_its_page_knows_more() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800)");
        source.PopOut();
        source.Page.Does("page.runsOn(46800)");

        source.BringBack(at: StreamToElement + 46800 + 7200, rate: 1);
        StaTestThread.PumpFor(100);
        Assert.Empty(source.Page.Writes);
        Assert.False(source.Page.Paused);

        source.Page.Does("page.learnsTheEnd()");   // with the next piece of the stream
        StaTestThread.PumpFor(150);

        source.Expect(46800 + 7200, 1);
        Assert.Equal([$"{A} seekTo={StreamToElement + 46800 + 7200}"], source.Page.Writes);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Speed_does_not_wait_for_a_live_stream_at_its_old_end(bool paused) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800)");
        source.PopOut();
        source.Page.Does("page.runsOn(46800)");

        source.BringBack(at: StreamToElement + 54000, paused: paused);
        source.Expect(46800, 1.5);
        Assert.Equal(paused, source.Page.Paused);
        Assert.Equal([$"{A} playbackRate=1.5"], source.Page.Writes);

        if (!paused) source.Page.Does("page.learnsTheEnd()");
        source.WaitForReturn();
        source.Expect(54000, 1.5);
        Assert.Equal(paused, source.Page.Paused);
        Assert.Null(source.Notice);
        Assert.Equal("true", source.Page.Does("page.window.__piplayWait === undefined"));
    });

    [Theory]
    [InlineData(46803)]   // it stood at the live picture
    [InlineData(47100)]   // or five minutes behind
    public void A_live_stream_that_ran_on_during_the_Popout_goes_to_its_old_end_first(int oldEnd) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800)");
        source.PopOut();
        source.Page.Does($"page.runsOn({oldEnd})");

        source.BringBack(at: StreamToElement + 46800 + 1200, rate: 1);
        source.WaitForReturn(200);

        source.Expect(46800 + 1200, 1);
        Assert.Equal([$"{A} currentTime={oldEnd}", $"{A} currentTime={46800 + 1200}"], source.Page.Writes);
    });

    [Fact]
    public void A_live_stream_pops_out_at_its_moment_during_an_ad_too() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"(page.goesLive({StreamToElement}, 46800), page.ad(true))");

        source.PopOut();

        Assert.Equal($"{Watch(A)}&t={StreamToElement + 46800}s", source.Popout!.CurrentUrlForTests);
    });

    [Fact]
    public void A_live_stream_that_YouTube_takes_back_is_set_again() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800)");
        source.PopOut();
        source.AfterWrite = () => source.Page.Does("page.values.currentTime = 46800");

        source.BringBack(at: StreamToElement + 46800 + 120, rate: 1);
        source.WaitForReturn();

        source.Expect(46800 + 120, 1);
        Assert.Equal(2, source.Page.Writes.Length);
    });

    [Fact]
    public void A_live_stream_that_cannot_be_rewound_has_no_place_to_carry() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800, false)");

        source.PopOut();
        Assert.Equal(Watch(A), source.Popout!.CurrentUrlForTests);

        source.BringBack(at: null, rate: 1);
        StaTestThread.PumpFor(150);

        Assert.Empty(source.Page.Writes);
        Assert.False(source.Page.Paused);
    });

    [Fact]
    public void A_live_stream_that_an_ad_moves_on_still_goes_to_the_Popouts_moment() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800)");
        source.PopOut();
        source.Page.Does("page.ad(true)");
        source.BringBack(at: StreamToElement + 46200, rate: 1);   // ten minutes behind
        Assert.Empty(source.Page.Writes);

        source.Page.Does("(page.ad(false), page.values.currentTime = 46810)");   // by the length of the ad (seen once)
        StaTestThread.PumpFor(150);

        source.Expect(46200, 1);
    });

    [Theory]
    [InlineData("page.press(['.ytp-live-badge', '.ytp-button', 'button', '.ytp-chrome-bottom', '#movie_player'])")]
    [InlineData("page.input('keydown', ['.ytp-live-badge', '.ytp-button', 'button', '.ytp-chrome-bottom', '#movie_player'], { key: 'Enter' })")]
    public void LIVE_pressed_just_as_an_ad_ends_stays(string press) => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800)");
        source.PopOut();
        source.Page.Does("page.ad(true)");
        source.BringBack(at: StreamToElement + 46200, rate: 1);

        source.Page.Does($"(page.ad(false), {press}, page.values.currentTime = 46930)");   // a jump that an ad can make as well
        StaTestThread.PumpFor(150);

        source.Expect(46930, 1);
        Assert.Empty(source.Page.Writes);
    });

    [Fact]
    public void A_live_stream_that_cannot_be_rewound_takes_no_place_either() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.Page.Does($"page.goesLive({StreamToElement}, 46800, false)");
        source.PopOut();

        // The Popout closed during an ad. Then nobody can tell that the stream cannot be rewound, and it has a place.
        source.BringBack(at: StreamToElement + 46800 + 120);
        source.WaitForReturn(200);

        Assert.Equal([$"{A} playbackRate=1.5"], source.Page.Writes);
        Assert.False(source.Page.Paused);
        Assert.Equal("true", source.Page.Does("page.window.__piplayWait === undefined"));   // and PiPlay has finished
    });

    // --- A speed can wait without a time ---

    [Fact]
    public void A_known_speed_waits_even_if_nobody_knows_the_time() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.Page.Does("page.ad(true)");
        source.BringBack(at: null);
        Assert.Empty(source.Page.Writes);

        source.AdEnds();
        StaTestThread.PumpFor(150);

        source.Expect(60, 1.5);
        Assert.Single(source.Page.Writes);
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        App.SharedWebViewEnvironment.EnvironmentForTests = null;
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
    });
}
