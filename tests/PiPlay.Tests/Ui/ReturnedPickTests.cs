using System.Windows;
using PiPlay.Services;
using Source = PiPlay.Tests.SourcePlaybackTests.Source;

namespace PiPlay.Tests;

/// <summary>
/// Somebody picks a time or a speed in the moments around a return (spec 14). The pick counts, and what
/// they did not touch still comes back from the Popout. An independent reviewer found these cases (#92).
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ReturnedPickTests : IDisposable
{
    private const string A = "AAAAAAAAAAA";
    private const string B = "BBBBBBBBBBB";
    private const string Watch = "https://www.youtube.com/watch?v=";

    /// <summary>An ad is over, and YouTube loads the video, which it will start at 60 seconds. 200 at 1.5 waits.</summary>
    private static Source ThatBuffers()
    {
        var source = Source.WithAPositionThatWaits();
        source.Buffers(start: 60);
        source.AdEnds();
        StaTestThread.PumpFor(150);
        Assert.Empty(source.Page.Writes);
        return source;
    }

    private static void Start(Source source, int at = 60)
    {
        source.Starts(at);
        source.WaitForReturn();
    }

    // --- A return that loads a page ---

    /// <summary>The Popout went on to B and closed at 200 seconds. The main window opens B there.</summary>
    /// <param name="startsAt">Where YouTube starts it if the address does not say.</param>
    private static Source ThatLoadsB(int at = 200, bool paused = false, int startsAt = 0)
    {
        var source = new Source { LoadsSlowly = true };
        source.PopOut();
        source.BringBack(at, paused: paused, video: B);
        Assert.Equal($"{Watch}{B}{(at == 0 ? "" : $"&t={at}s")}", source.Opened);
        source.StartsLoading(B);
        if (at == 0) source.Page.Does($"page.values.currentTime = {startsAt}");
        return source;
    }

    // The dispatcher can be busy for the whole 150 ms while gates share the machine.
    // Keep the observation period and require the real return listener to finish too.
    private static void WaitForReturn(Source source) => source.WaitForReturn();

    [Theory]
    [InlineData("nobody picks", "0", 200)]
    [InlineData("it plays on", "page.values.currentTime = 205", 205)]
    [InlineData("someone picks 754", "page.values.currentTime = 754", 754)]
    [InlineData("someone goes back to the start", "page.values.currentTime = 0", 0)]
    public void A_page_that_opened_at_the_position_is_not_moved_when_it_has_loaded(string meanwhile, string happens, int at) =>
        StaTestThread.Invoke(() =>
        {
            _ = meanwhile;
            var source = ThatLoadsB();

            source.Page.Does(happens);
            source.HasLoaded();
            WaitForReturn(source);

            source.Expect(at, 1.5);
            Assert.Equal([$"{B} playbackRate=1.5"], source.Page.Writes);
        });

    [Fact]
    public void A_speed_picked_before_the_page_has_loaded_stays() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        StaTestThread.PumpFor(150);   // the video plays, and the page still loads

        source.Page.Does("page.pickSpeed(2)");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        source.Expect(200, 2);
    });

    [Fact]
    public void A_pause_before_the_page_has_loaded_stays() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();

        source.Page.Does("page.media.paused = true");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void What_is_picked_in_the_first_moment_of_the_page_stays() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();

        source.Page.Does("page.pickSpeed(2)");   // before PiPlay's timer has come round once
        StaTestThread.PumpFor(150);
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        source.Expect(200, 2);
    });

    [Fact]
    public void A_link_that_names_a_time_before_the_page_begins_counts() => StaTestThread.Invoke(() =>
    {
        var source = new Source { LoadsSlowly = true };
        source.PopOut();
        source.BringBack(at: 0, video: B);
        source.Window.NavigateTo($"{Watch}{B}&t=300s");   // from another program, say

        source.StartsLoading(B);
        source.HasLoaded();
        WaitForReturn(source);

        source.Expect(300, 1.5);
    });

    [Fact]
    public void Another_video_opened_before_the_page_has_loaded_is_left_alone() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.PageIsNow($"{Watch}{A}", $"(page.address = '{Watch}{A}', page.setVideo('{A}', 12), page.media.paused = true, page.media.muted = true, page.media.played.length = 0)");
        source.Ran.Clear();

        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
        Assert.Equal("true", source.Page.Does("page.media.muted"));
        source.Expect(12, 1);
    });

    [Fact]
    public void The_speed_comes_back_as_soon_as_the_video_plays_and_the_sound_when_the_page_is_there() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.Page.Does("page.media.muted = true");
        source.WaitUntil(() => source.Page.Speed == 1.5);
        source.Expect(200, 1.5);

        source.HasLoaded();
        source.WaitForReturn();

        Assert.Equal("[0.4,false]", source.Page.Does("[page.media.volume, page.media.muted]"));
        Assert.Equal("[true,0]", source.Page.Does(   // and nothing is left behind
            "[page.window.__piplayWait === undefined, page.window.listeners.length + page.document.listeners.length]"));
    });

    [Theory]
    [InlineData("the key", "(page.key('m'), page.media.muted = true)")]
    [InlineData("the key, Russian keyboard", "(page.key('ь', { keyCode: 77 }), page.media.muted = true)")]
    [InlineData("the button", "(page.press(['.ytp-mute-button', '.ytp-volume-area', '#movie_player']), page.media.muted = true)")]
    [InlineData("Enter on the button", "(page.input('keydown', ['.ytp-mute-button', '.ytp-volume-area', 'button', '#movie_player'], { key: 'Enter' }), page.media.muted = true)")]
    [InlineData("the slider", "(page.input('keydown', ['.ytp-volume-panel', '#movie_player'], { key: 'Home' }), page.media.muted = true)")]
    public void A_sound_picked_before_the_page_has_loaded_stays(string with, string press) => StaTestThread.Invoke(() =>
    {
        _ = with;
        var source = ThatLoadsB();
        StaTestThread.PumpFor(150);   // time and speed are settled by now

        source.Page.Does(press);
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.Equal("true", source.Page.Does("page.media.muted"));
    });

    [Fact]
    public void A_key_that_only_passes_the_mute_button_is_no_pick() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.Page.Does("page.media.muted = true");
        StaTestThread.PumpFor(150);

        source.Page.Does($"page.input('keydown', ['.ytp-mute-button', '.ytp-volume-area', 'button', {InPlayer}], {{ key: 'Tab', keyCode: 9 }})");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.Equal("[0.4,false]", source.Page.Does("[page.media.volume, page.media.muted]"));
    });

    [Fact]
    public void A_waiting_volume_and_play_do_not_move_to_another_video_as_the_page_loads() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        StaTestThread.PumpFor(100);
        source.AfterLook = () => source.PageIsNow($"{Watch}{A}",
            $"(page.address = '{Watch}{A}', page.setVideo('{A}', 12), page.media.volume = 0.7, page.media.muted = true, page.media.paused = true, page.media.played.length = 0)");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.Equal("[0.7,true]", source.Page.Does("[page.media.volume, page.media.muted]"));
        Assert.True(source.Page.Paused);
        source.Expect(12, 1);
    });

    [Fact]
    public void A_sound_picked_just_before_PiPlay_sets_it_stays() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        StaTestThread.PumpFor(150);

        source.AfterLook = () => source.Page.Does("(page.key('m'), page.media.muted = true)");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.Equal("true", source.Page.Does("page.media.muted"));
    });

    [Fact]
    public void A_check_that_reaches_a_busy_page_late_forgets_no_press() => StaTestThread.Invoke(() =>
    {
        var source = new Source();
        source.PopOut();
        source.SlowWith = script => script.EndsWith(YouTubeDomBridge.SuppressPlaybackScript, StringComparison.Ordinal);
        StaTestThread.PumpFor(1200);   // PiPlay checks every second that the video is silent
        source.BringBack(at: 200);

        source.Page.Does("page.key('m')");   // the page hears it before the check
        source.SlowWith = _ => false;
        source.AnswerNow();
        StaTestThread.PumpFor(150);

        Assert.Equal("true", source.Page.Does("page.media.muted"));
        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData(false, "0", false)]
    [InlineData(true, "0", false)]
    [InlineData(true, "page.key('k')", true)]
    [InlineData(true, "page.media.played.length = 1", true)]
    public void A_page_that_does_not_take_sound_and_play_when_it_loads_gets_them_later_unless_superseded(
        bool unplayed, string meanwhile, bool paused) => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.Page.Does("page.media.muted = true");
        if (unplayed) source.Page.Does("(page.media.paused = true, page.media.played.length = 0)");
        StaTestThread.PumpFor(150);

        source.AfterLook = () => source.Page.Does("page.hasVideo = false");
        source.HasLoaded();
        Assert.Equal("true", source.Page.Does("page.media.muted"));
        source.Page.Does($"(page.hasVideo = true, {meanwhile})");
        StaTestThread.PumpFor(150);

        Assert.Equal("[0.4,false]", source.Page.Does("[page.media.volume, page.media.muted]"));
        Assert.Equal(paused, source.Page.Paused);
        Assert.Equal("true", source.Page.Does("page.window.__piplayWait === undefined"));
    });

    [Theory]
    [InlineData("0", false)]
    [InlineData("page.key('k')", true)]
    public void A_video_that_disappears_after_retiming_gets_play_unless_someone_picked(string meanwhile, bool paused) =>
        StaTestThread.Invoke(() =>
        {
            var source = new Source();
            source.PopOut();
            source.AfterWrite = () => source.Page.Does("page.hasVideo = false");
            source.BringBack(at: 200);
            Assert.True(source.Page.Paused);
            source.Page.Does($"(page.hasVideo = true, {meanwhile})");
            WaitForReturn(source);

            Assert.Equal(paused, source.Page.Paused);
            source.Expect(200, 1.5);
            Assert.Equal([$"{A} currentTime=200", $"{A} playbackRate=1.5"], source.Page.Writes);
        });

    [Fact]
    public void A_video_that_somebody_keeps_from_starting_is_not_started() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.Buffers(start: 200);
        StaTestThread.PumpFor(100);

        source.Page.Does("(page.key('k'), page.media.paused = true)");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
    });

    [Fact]
    public void A_page_that_does_not_start_its_video_is_started_when_it_has_loaded() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.Page.Does("(page.media.paused = true, page.media.played.length = 0)");

        source.HasLoaded();
        WaitForReturn(source);

        Assert.False(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("0", false, "[0.4,false]")]
    [InlineData("page.key('k')", true, "[0.4,false]")]
    [InlineData("page.key('m')", false, "[0.7,true]")]
    [InlineData("page.load(page.address, page.video, 200)", true, "[0.7,true]")]
    public void A_timer_look_during_replay_keeps_play_and_sound_on_the_same_page(string meanwhile, bool paused, string sound) =>
        StaTestThread.Invoke(() =>
        {
            var source = ThatLoadsB();
            const string setup = "(page.media.paused = true, page.media.played.length = 0, page.media.volume = 0.7, page.media.muted = true)";
            source.Page.Does(setup);
            source.AfterLook = () =>
            {
                var wait = source.Page.Does("page.window.__piplayWait.id").Trim('"');
                source.Page.Does($"({meanwhile}, {setup})");
                source.Page.Run(YouTubeDomBridge.BuildWaitingLookScript(wait));
            };

            source.HasLoaded();

            Assert.Equal(paused, source.Page.Paused);
            Assert.Equal(sound, source.Page.Does("[page.media.volume, page.media.muted]"));
        });

    [Fact]
    public void A_page_that_loads_itself_again_does_not_bring_back_what_a_pick_replaced() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(at: 0, startsAt: 340);
        source.Buffers(start: 340);
        StaTestThread.PumpFor(100);
        source.Page.Does("(page.press(['.ytp-progress-bar-container', '#movie_player']), page.pickSpeed(2))");
        StaTestThread.PumpFor(100);

        source.StartsLoadingAgain(B, at: 754);
        StaTestThread.PumpFor(100);
        source.HasLoaded();
        StaTestThread.PumpFor(100);

        Assert.Empty(source.Page.Writes);
    });

    [Theory]
    [InlineData("page.pickSpeed(2)", 0, 2)]
    [InlineData("page.press(['.ytp-progress-bar-container'])", 90, 1.5)]
    public void A_pick_in_the_first_moment_of_a_reload_replaces_only_that_value(string pick, int at, double speed) =>
        StaTestThread.Invoke(() =>
        {
            var source = ThatLoadsB(at: 0, startsAt: 340);
            source.StartsLoadingAgain(B, at: 90);
            source.Page.Does(pick);
            source.HasLoaded();
            WaitForReturn(source);

            source.Expect(at, speed);
            Assert.Single(source.Page.Writes);
        });

    [Fact]
    public void A_reload_during_a_look_listens_before_the_next_tick() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(at: 0, startsAt: 340);
        source.Buffers(start: 340);
        source.AfterLook = () =>
        {
            source.StartsLoadingAgain(B, at: 90);
            source.Page.Does("page.pickSpeed(2)");
        };
        source.WaitUntil(() => source.AfterLook is null);
        Assert.Null(source.AfterLook);
        source.HasLoaded();
        WaitForReturn(source);

        source.Expect(0, 2);
        Assert.Equal([$"{B} currentTime=0"], source.Page.Writes);
    });

    [Fact]
    public void A_page_that_loads_itself_again_is_no_jump_whoever_looks_first() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(at: 0, startsAt: 340);
        source.Buffers(start: 340);
        StaTestThread.PumpFor(100);

        source.StartsLoadingAgain(B, at: 90);
        source.HasLoaded();   // so the first look at the new page is not the wait's own
        StaTestThread.PumpFor(100);

        source.Expect(0, 1.5);
    });

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(3, 0, 3)]
    [InlineData(6, 0, 6)]
    [InlineData(6, 5, 0)]   // YouTube resumed elsewhere
    public void A_video_already_playing_from_zero_is_not_started_over(int at, int began, int expected) => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(at: 0, startsAt: at);
        source.Page.Does($"page.media.played = {{ length: 1, start: () => {began}, end: () => {at} }}");
        source.HasLoaded();
        WaitForReturn(source);
        source.Expect(expected, 1.5);
        if (expected == at) Assert.Equal([$"{B} playbackRate=1.5"], source.Page.Writes);
    });

    [Theory]
    [InlineData("nobody picks", "0", 0)]
    [InlineData("someone picks 754", "(page.press(['.ytp-progress-bar-container', '#movie_player']), page.values.currentTime = 754)", 754)]
    public void A_return_to_the_very_start_is_no_unknown_place(string meanwhile, string happens, int at) => StaTestThread.Invoke(() =>
    {
        _ = meanwhile;
        var source = ThatLoadsB(at: 0, startsAt: 340);   // YouTube goes on where it saw this person last
        source.Buffers(start: 0);                        // but at first its player tells zero
        StaTestThread.PumpFor(100);
        source.Buffers(start: 340);
        StaTestThread.PumpFor(100);

        source.Page.Does(happens);
        source.Starts(at: at == 0 ? 340 : at);
        StaTestThread.PumpFor(100);
        source.HasLoaded();
        StaTestThread.PumpFor(100);

        source.Expect(at, 1.5);
    });

    // --- The same, paused in the Popout. YouTube starts the page's video all the same. ---

    [Fact]
    public void A_paused_video_stops_as_soon_as_it_plays_and_stays_so() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.WaitUntil(() => source.Page.Paused);
        Assert.True(source.Page.Paused);

        source.HasLoaded();
        source.WaitForReturn();

        Assert.True(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_paused_video_is_not_stopped_again_once_someone_plays_it() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.WaitUntil(() => source.Page.Paused);

        source.Page.Does("page.media.paused = false");
        source.HasLoaded();
        WaitForReturn(source);

        Assert.False(source.Page.Paused);
    });

    private const string InPlayer = "'#movie_player', '.html5-video-player'";

    [Theory]
    [InlineData("the picture", $"page.press([{InPlayer}])")]
    [InlineData("the play button", $"page.press(['.ytp-play-button', '.ytp-button', 'button', '.ytp-chrome-bottom', {InPlayer}])")]
    [InlineData("the key K", "page.key('k')")]
    [InlineData("the key K, Russian keyboard", "page.key('л', { keyCode: 75 })")]
    [InlineData("Space", "page.key(' ')")]
    [InlineData("Enter on the play button", $"page.input('keydown', ['.ytp-play-button', '.ytp-button', 'button', {InPlayer}], {{ key: 'Enter' }})")]
    public void A_paused_video_that_someone_plays_while_it_starts_plays_on(string with, string press) => StaTestThread.Invoke(() =>
    {
        _ = with;
        var source = ThatLoadsB(paused: true);
        source.Buffers(start: 200);
        StaTestThread.PumpFor(100);

        source.Page.Does(press);
        source.Starts(at: 200);
        source.HasLoaded();
        WaitForReturn(source);

        Assert.False(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_paused_video_that_does_not_start_by_itself_is_played_by_whoever_plays_it() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.Page.Does("(page.media.paused = true, page.media.played.length = 0)");
        source.HasLoaded();
        StaTestThread.PumpFor(150);
        Assert.True(source.Page.Paused);

        source.Page.Does("(page.media.paused = false, page.media.played.length = 1)");   // the keyboard's media key: no press in the page
        StaTestThread.PumpFor(150);

        Assert.False(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("the gear", $"page.press(['.ytp-settings-button', '.ytp-button', {InPlayer}])")]
    [InlineData("the menu", $"page.press(['.ytp-settings-menu', {InPlayer}])")]
    [InlineData("full screen", $"page.press(['.ytp-fullscreen-button', '.ytp-button', {InPlayer}])")]
    [InlineData("captions", $"page.press(['.ytp-subtitles-button', '.ytp-button', {InPlayer}])")]
    [InlineData("Enter on the captions button", $"page.input('keydown', ['.ytp-subtitles-button', '.ytp-button', 'button', {InPlayer}], {{ key: 'Enter' }})")]
    [InlineData("Space on the captions button", $"page.input('keydown', ['.ytp-subtitles-button', '.ytp-button', 'button', {InPlayer}], {{ key: ' ' }})")]
    [InlineData("Space on the Like button", "page.input('keydown', ['button'], { key: ' ' })")]
    [InlineData("the mute button", $"page.press(['.ytp-mute-button', '.ytp-volume-area', {InPlayer}])")]
    [InlineData("the end of the seek bar", $"page.press(['.ytp-chrome-bottom', {InPlayer}])")]
    [InlineData("Enter on a link of the page", "page.key('Enter')")]
    [InlineData("a right click on the picture", $"page.press([{InPlayer}], {{ button: 2 }})")]
    [InlineData("typing a search", "page.input('keydown', ['input'], { key: ' ' })")]
    public void A_press_that_plays_nothing_leaves_the_pause_waiting(string what, string press) => StaTestThread.Invoke(() =>
    {
        _ = what;
        var source = ThatLoadsB(paused: true);
        source.Buffers(start: 200);
        StaTestThread.PumpFor(100);

        source.Page.Does(press);
        source.Starts(at: 200);
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
    });

    [Theory]
    [InlineData($"page.press(['.ytp-live-badge', '.ytp-button', 'button', '.ytp-chrome-bottom', {InPlayer}])")]
    [InlineData($"page.input('keydown', ['.ytp-live-badge', '.ytp-button', 'button', '.ytp-chrome-bottom', {InPlayer}], {{ key: 'Enter' }})")]
    public void LIVE_plays_a_stream_that_was_paused_in_the_Popout(string press) => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.Page.Does("page.goesLive(0, 0)");
        source.Buffers(start: 200);
        StaTestThread.PumpFor(100);

        source.Page.Does(press);
        source.Starts(at: 3000);
        source.HasLoaded();
        source.WaitForReturn();

        Assert.False(source.Page.Paused);
        source.Expect(3000, 1.5);
    });

    [Fact]
    public void A_press_on_the_bar_moves_a_paused_video_and_leaves_it_paused() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.Buffers(start: 200);
        StaTestThread.PumpFor(100);

        source.Page.Does($"page.press(['.ytp-progress-bar-container', '.ytp-chrome-bottom', {InPlayer}])");
        source.Starts(at: 754);
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
        source.Expect(754, 1.5);
    });

    [Fact]
    public void A_video_that_somebody_stops_and_plays_just_before_the_pause_plays_on() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);

        source.AfterLook = () => source.Page.Does("(page.key('k'), page.key('k'))");   // it saw the video play
        source.WaitUntil(() => source.AfterLook is null && source.Page.Speed == 1.5);

        Assert.False(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void An_ad_that_begins_just_before_the_pause_plays_on() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);

        source.AfterLook = () => source.Page.Does("(page.ad(true), page.videoTime = 200)");   // it saw the video play
        source.WaitUntil(() => source.AfterLook is null);
        Assert.False(source.Page.Paused);
        Assert.Empty(source.Page.Writes);

        source.AdEnds();
        source.WaitUntil(() => source.Page.Paused && source.Page.Speed == 1.5);
        Assert.True(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("Play", $"page.press(['.ytp-play-button', '.ytp-button', 'button', {InPlayer}])")]
    [InlineData("the key K", "page.key('k')")]
    [InlineData("Skip", $"page.press(['.ytp-skip-ad-button', 'button', {InPlayer}])")]
    [InlineData("the keyboard's media key", "0")]
    public void An_ad_that_has_stood_still_since_the_pop_out_is_left_to_whoever_goes_on_with_it(string with, string press) => StaTestThread.Invoke(() =>
    {
        _ = with;
        var source = new Source();
        source.Page.Does("(page.ad(true), page.videoTime = 60)");   // Auto pops out during it, say
        source.PopOut();
        source.BringBack(at: 200, paused: true);
        StaTestThread.PumpFor(100);
        Assert.True(source.Page.Paused);

        source.Page.Does($"({press}, page.media.paused = false)");
        StaTestThread.PumpFor(100);
        source.AdEnds();
        StaTestThread.PumpFor(150);

        Assert.False(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_press_on_an_ad_says_nothing_about_the_video() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.Page.Does("(page.ad(true), page.videoTime = 200)");
        StaTestThread.PumpFor(100);

        source.Page.Does($"(page.press([{InPlayer}]), page.press([{InPlayer}]))");   // it stops the ad and lets it go on
        source.AdEnds();
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
    });

    [Fact]
    public void Another_video_opened_just_before_the_pause_plays_on() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);

        source.AfterLook = () => source.PageIsNow($"{Watch}{A}", $"(page.address = '{Watch}{A}', page.setVideo('{A}', 12))");
        source.WaitUntil(() => source.AfterLook is null);

        Assert.False(source.Page.Paused);
        source.Expect(12, 1);
    });

    // --- The same page again, and it is slow: a press comes before PiPlay's first look ---

    [Theory]
    [InlineData("the bar", $"(page.press(['.ytp-progress-bar-container', '.ytp-chrome-bottom', {InPlayer}]), page.values.currentTime = 754)", 754, 1.5)]
    [InlineData("the speed menu", "page.pickSpeed(2)", 200, 2)]
    public void A_pick_before_PiPlay_looks_stays(string what, string pick, int at, double speed) => StaTestThread.Invoke(() =>
    {
        _ = what;
        var source = new Source();
        source.PopOut();
        source.SlowWith = _ => true;   // the main window shows the page again, and the page is busy
        source.BringBack(at: 200);

        source.Page.Does(pick);
        source.SlowWith = _ => false;
        source.AnswerNow();
        StaTestThread.PumpFor(150);

        source.Expect(at, speed);
    });

    [Theory]
    [InlineData("somebody", $"(page.press([{InPlayer}]), page.media.paused = false)", false)]
    [InlineData("YouTube itself", "page.media.paused = false", true)]
    public void A_paused_video_that_plays_before_PiPlay_looks(string because, string plays, bool isPaused) => StaTestThread.Invoke(() =>
    {
        _ = because;
        var source = new Source();
        source.PopOut();
        source.SlowWith = _ => true;
        source.BringBack(at: 200, paused: true);

        source.Page.Does(plays);
        source.SlowWith = _ => false;
        source.AnswerNow();
        StaTestThread.PumpFor(150);

        Assert.Equal(isPaused, source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void An_ad_before_a_paused_video_is_left_alone() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.Page.Does("(page.ad(true), page.videoTime = 200)");
        source.HasLoaded();
        StaTestThread.PumpFor(150);
        Assert.False(source.Page.Paused);

        source.AdEnds();
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
    });

    [Fact]
    public void A_page_that_does_not_load_leaves_nothing_waiting_but_the_speed() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();

        source.HasLoaded(succeeded: false);
        WaitForReturn(source);

        Assert.Null(source.Window.PendingReturnReplayForTests);
        source.Expect(200, 1.5);
        Assert.Equal("true", source.Page.Does("page.window.__piplayWait === undefined"));
    });

    // --- A jump that no press explains: a line of the transcript, a media key, a key for chapters ---

    [Theory]
    [InlineData(true, 61)]
    [InlineData(false, 61)]
    [InlineData(true, 59)]
    [InlineData(false, 59)]
    public void A_one_second_jump_while_paused_replaces_only_the_time(bool afterLook, int at) =>
        StaTestThread.Invoke(() =>
        {
            var source = new Source(at: 60);
            source.PopOut();
            void Jump() => source.Page.Does($"page.values.currentTime = {at}");
            if (afterLook) source.AfterLook = Jump; else source.AfterWrite = Jump;

            source.BringBack(at: 200, paused: true);
            WaitForReturn(source);

            Assert.True(source.Page.Paused);
            source.Expect(at, 1.5);
            Assert.Equal(afterLook ? [$"{A} playbackRate=1.5"] : [$"{A} currentTime=200", $"{A} playbackRate=1.5"], source.Page.Writes);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_jump_between_the_look_and_the_write_stays(bool delayNextLook) => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        // A jump invalidates the first write, including its speed. The next look
        // must keep the jump and retry only the speed, even on a busy page.
        var waiting = false;
        source.AfterLook = () =>
        {
            source.Page.Does("page.values.currentTime = 900");
            if (delayNextLook)
                source.SlowWith = script => SourcePlaybackTests.IsLook(script) && (waiting = true);
        };
        if (delayNextLook)
        {
            source.WaitUntil(() => waiting);
            source.Expect(900, 1);
            Assert.Empty(source.Page.Writes);
            source.SlowWith = _ => false;
            source.AnswerNow();
        }
        WaitForReturn(source);

        source.Expect(900, 1.5);
        Assert.Equal([$"{A} playbackRate=1.5"], source.Page.Writes);
    });

    [Fact]
    public void A_jump_between_the_write_and_the_next_look_stays() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        source.AfterWrite = () => source.Page.Does("page.values.currentTime = 900");
        WaitForReturn(source);

        source.Expect(900, 1.5);
        Assert.Equal([$"{A} currentTime=200", $"{A} playbackRate=1.5"], source.Page.Writes);
    });

    [Fact]
    public void A_place_that_the_player_takes_back_to_where_it_stood_is_set_again() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        source.AfterWrite = () => source.Page.Does("page.values.currentTime = 60");
        StaTestThread.PumpFor(150);

        source.Expect(200, 1.5);
        Assert.Equal([$"{A} currentTime=200", $"{A} playbackRate=1.5", $"{A} currentTime=200"], source.Page.Writes);
    });

    [Fact]
    public void The_player_is_asked_again_three_times_and_then_left_alone() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        void TakeBack()
        {
            source.Page.Does("page.values.currentTime = 60");
            source.AfterWrite = TakeBack;
        }
        source.AfterWrite = TakeBack;
        source.WaitForReturn(250);

        source.Expect(60, 1.5);
        Assert.Equal(3, source.Page.Writes.Count(w => w == $"{A} currentTime=200"));
    });

    [Fact]
    public void A_jump_while_the_video_buffers_stays() => StaTestThread.Invoke(() =>
    {
        var source = ThatBuffers();

        source.Page.Does("page.videoTime = 900");
        StaTestThread.PumpFor(150);
        Start(source, at: 900);

        source.Expect(900, 1.5);
    });

    // --- Speeds that somebody picks while the returned one waits ---

    [Theory]
    [InlineData("the mouse in the menu", "page.pickSpeed(2)")]
    [InlineData("Shift+period, US keyboard", "(page.input('keydown', [], { key: '>', keyCode: 190, shiftKey: true }), page.youTubeSetsSpeed(2))")]
    [InlineData("Shift+period, Norwegian keyboard", "(page.input('keydown', [], { key: ':', keyCode: 190, shiftKey: true }), page.youTubeSetsSpeed(2))")]
    [InlineData("Shift+comma, Norwegian keyboard", "(page.input('keydown', [], { key: ';', keyCode: 188, shiftKey: true }), page.youTubeSetsSpeed(2))")]
    [InlineData("Enter in the menu", "(page.input('keydown', ['.ytp-menuitem', '.ytp-settings-menu', '.ytp-popup', '#movie_player'], { key: 'Enter', keyCode: 13 }), page.input('click', ['.ytp-settings-menu', '.ytp-popup'], { isTrusted: false }), page.youTubeSetsSpeed(2))")]
    [InlineData("an arrow on the slider", "(page.input('keydown', ['input', '.ytp-settings-menu', '.ytp-popup', '#movie_player'], { key: 'ArrowUp', keyCode: 38 }), page.youTubeSetsSpeed(2))")]
    [InlineData("dragging the slider", "(page.input('pointerdown', ['input', '.ytp-settings-menu', '.ytp-popup']), page.now += 1500, page.youTubeSetsSpeed(2), page.now += 1500, page.input('pointerup', []))")]
    public void A_picked_speed_stays_and_the_time_still_comes_back(string with, string press) => StaTestThread.Invoke(() =>
    {
        _ = with;
        var source = ThatBuffers();

        source.Page.Does(press);
        Start(source);

        source.Expect(200, 2);
        Assert.Equal([$"{A} currentTime=200"], source.Page.Writes);
    });

    [Theory]
    [InlineData("between the look and the write", true, 2, 2)]
    [InlineData("between the write and the next look", false, 2, 2)]
    [InlineData("back by YouTube itself", false, 1, 1.5)]
    public void A_speed_that_changes_without_a_known_press(string when, bool afterLook, int to, double stands) => StaTestThread.Invoke(() =>
    {
        _ = when;
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        void Change() => source.Page.Does($"page.youTubeSetsSpeed({to})");
        if (afterLook) source.AfterLook = Change; else source.AfterWrite = Change;
        WaitForReturn(source);

        source.Expect(200, stands);
    });

    [Theory]
    [InlineData("(page.ad(true), page.key('>', { keyCode: 190, shiftKey: true }), page.ad(false), page.youTubeSetsSpeed(1.25))")]
    [InlineData("(page.press(['.ytp-settings-menu']), page.document.emit('ratechange', { target: {} }))")]
    public void A_rate_change_on_another_element_or_after_a_press_during_an_ad_is_no_pick(string action) => StaTestThread.Invoke(() =>
    {
        var source = ThatBuffers();
        source.Page.Does(action);
        Start(source);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_slider_that_was_let_go_picks_nothing_any_more() => StaTestThread.Invoke(() =>
    {
        var source = ThatBuffers();

        source.Page.Does("(page.input('pointerdown', ['input', '.ytp-settings-menu', '.ytp-popup']), page.input('pointerup', []), page.now += 1500, page.youTubeSetsSpeed(1.25))");
        Start(source);   // YouTube has started it at a speed of its own

        source.Expect(200, 1.5);
    });

    [Theory]
    [InlineData("the key L, Greek keyboard", "page.key('λ', { keyCode: 76 })")]
    [InlineData("5 on the number pad", "page.key('5', { keyCode: 101 })")]
    [InlineData("an arrow up on the bar", $"page.input('keydown', ['.ytp-progress-bar', '.ytp-progress-bar-container', '.ytp-chrome-bottom', {InPlayer}], {{ key: 'ArrowUp' }})")]
    public void A_key_that_moves_the_video_a_little_counts(string what, string press) => StaTestThread.Invoke(() =>
    {
        _ = what;
        var source = ThatBuffers();

        source.Page.Does(press);
        Start(source, at: 61);   // so near that the numbers alone say nothing

        source.Expect(61, 1.5);
    });

    // --- A pop-out that fails puts back what was there ---

    [Fact]
    public void A_sound_picked_before_a_pop_out_that_fails_is_heard_again() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.Page.Does($"(page.input('keydown', ['.ytp-volume-panel', {InPlayer}], {{ key: 'ArrowUp' }}), page.media.volume = 0.7)");

        source.FailToPopOut();
        Assert.Equal("[0.7,false]", source.Page.Does("[page.media.volume, page.media.muted]"));
        Assert.False(source.Page.Paused);

        source.AdEnds();
        source.WaitForReturn();
        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_video_paused_and_played_before_a_pop_out_that_fails_plays_on() => StaTestThread.Invoke(() =>
    {
        var source = ThatBuffers();
        source.Page.Does("(page.key('k'), page.key('k'))");

        source.FailToPopOut();

        Assert.False(source.Page.Paused);
        Start(source);
        source.Expect(200, 1.5);
    });

    // --- Presses that move nothing ---

    [Theory]
    [InlineData("End on the page", "page.input('keydown', [], { key: 'End', keyCode: 35 })")]
    [InlineData("Home on the page", "page.input('keydown', [], { key: 'Home', keyCode: 36 })")]
    [InlineData("an arrow on the volume", "page.input('keydown', ['.ytp-volume-panel', '#movie_player'], { key: 'ArrowRight', keyCode: 39 })")]
    [InlineData("Home on the volume", "page.input('keydown', ['.ytp-volume-panel', '#movie_player', '.html5-video-player'], { key: 'Home', keyCode: 36 })")]
    [InlineData("an arrow in the menu", "page.input('keydown', ['.ytp-settings-menu', '.ytp-popup', '#movie_player'], { key: 'ArrowLeft', keyCode: 37 })")]
    [InlineData("a right click on the bar", "page.press(['.ytp-progress-bar-container'], { button: 2 })")]
    [InlineData("Shift+5", "page.input('keydown', [], { key: '%', keyCode: 53, shiftKey: true })")]
    [InlineData("a key that reaches the page behind the Popout", "(page.document.hidden = true, page.key('5'), page.document.hidden = false)")]
    public void A_press_that_moves_nothing_leaves_time_and_speed_waiting(string what, string press) => StaTestThread.Invoke(() =>
    {
        _ = what;
        var source = ThatBuffers();

        source.Page.Does(press);
        Start(source);

        source.Expect(200, 1.5);
        Assert.Equal([$"{A} currentTime=200", $"{A} playbackRate=1.5"], source.Page.Writes);
    });

    // --- Ends of the wait ---

    [Fact]
    public void Another_video_in_the_same_page_gets_nothing() => StaTestThread.Invoke(() =>
    {
        var source = ThatBuffers();

        source.PageIsNow(Watch + B, $"(page.address = '{Watch}{B}', page.setVideo('{B}', 12))");
        StaTestThread.PumpFor(150);

        source.Expect(12, 1);
        Assert.Empty(source.Page.Writes);
    });

    [Fact]
    public void An_address_of_the_page_itself_that_names_another_start_keeps_the_speed_waiting() => StaTestThread.Invoke(() =>
    {
        var source = ThatBuffers();

        source.PageIsNow($"{Watch}{A}&t=5s", $"page.address = '{Watch}{A}&t=5s'");
        StaTestThread.PumpFor(150);
        Start(source, at: 5);

        source.Expect(5, 1.5);
        Assert.Equal([$"{A} playbackRate=1.5"], source.Page.Writes);
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        App.SharedWebViewEnvironment.EnvironmentForTests = null;
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
    });
}
