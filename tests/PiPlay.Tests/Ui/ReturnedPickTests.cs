using System.Windows;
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
        StaTestThread.PumpFor(150);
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
            StaTestThread.PumpFor(150);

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
    public void The_speed_comes_back_as_soon_as_the_video_plays_and_the_sound_when_the_page_is_there() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.Page.Does("page.media.muted = true");
        StaTestThread.PumpFor(150);
        source.Expect(200, 1.5);

        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.Equal("[0.4,false]", source.Page.Does("[page.media.volume, page.media.muted]"));
        Assert.Equal("[true,0]", source.Page.Does(   // and nothing is left behind
            "[page.window.__piplayWait === undefined, page.window.listeners.length + page.document.listeners.length]"));
    });

    [Theory]
    [InlineData("the key", "(page.key('m'), page.media.muted = true)")]
    [InlineData("the button", "(page.press(['.ytp-mute-button', '.ytp-volume-area', '#movie_player']), page.media.muted = true)")]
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
    public void A_page_that_does_not_start_its_video_is_started_when_it_has_loaded() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB();
        source.Page.Does("(page.media.paused = true, page.media.played.length = 0)");

        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.False(source.Page.Paused);
        source.Expect(200, 1.5);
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
    [InlineData("nobody picks", "0", 0)]
    [InlineData("someone picks 754", "(page.press(['.ytp-progress-bar-container', '#movie_player']), page.values.currentTime = 754)", 754)]
    public void A_return_to_the_very_start_is_no_unknown_place(string meanwhile, string happens, int at) => StaTestThread.Invoke(() =>
    {
        _ = meanwhile;
        var source = ThatLoadsB(at: 0, startsAt: 340);   // YouTube goes on where it saw this person last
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
        StaTestThread.PumpFor(150);
        Assert.True(source.Page.Paused);

        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
        source.Expect(200, 1.5);
    });

    [Fact]
    public void A_paused_video_is_not_stopped_again_once_someone_plays_it() => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        StaTestThread.PumpFor(150);

        source.Page.Does("page.media.paused = false");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.False(source.Page.Paused);
    });

    [Theory]
    [InlineData("a click on the video", "page.press(['#movie_player'])")]
    [InlineData("the key k", "page.key('k')")]
    [InlineData("Space", "page.key(' ')")]
    [InlineData("Enter on a button of the player", "page.input('keydown', ['button', '#movie_player'], { key: 'Enter' })")]
    public void A_paused_video_that_someone_plays_first_plays(string with, string press) => StaTestThread.Invoke(() =>
    {
        _ = with;
        var source = ThatLoadsB(paused: true);
        source.Page.Does("(page.media.paused = true, page.media.played.length = 0)");   // for once YouTube does not start it
        StaTestThread.PumpFor(100);

        source.Page.Does($"({press}, page.media.paused = false, page.media.played.length = 1)");
        source.HasLoaded();
        StaTestThread.PumpFor(150);

        Assert.False(source.Page.Paused);
    });

    [Theory]
    [InlineData("page.press(['.ytp-settings-menu', '#movie_player'])")]
    [InlineData("page.press(['.ytp-mute-button', '.ytp-volume-area', '#movie_player'])")]
    [InlineData("page.key('Enter')")]                                    // a link somewhere on the page
    [InlineData("page.press(['#movie_player'], { button: 2 })")]
    [InlineData("page.input('keydown', ['input'], { key: ' ' })")]       // typing a search
    public void A_press_that_plays_nothing_leaves_the_pause_waiting(string press) => StaTestThread.Invoke(() =>
    {
        var source = ThatLoadsB(paused: true);
        source.Page.Does("(page.media.paused = true, page.media.played.length = 0)");
        StaTestThread.PumpFor(100);

        source.Page.Does($"({press}, page.media.paused = false, page.media.played.length = 1)");
        StaTestThread.PumpFor(150);

        Assert.True(source.Page.Paused);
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
        StaTestThread.PumpFor(150);

        Assert.Null(source.Window.PendingReturnReplayForTests);
        source.Expect(200, 1.5);
        Assert.Equal("true", source.Page.Does("page.window.__piplayWait === undefined"));
    });

    // --- A jump that no press explains: a line of the transcript, a media key, a key for chapters ---

    [Fact]
    public void A_jump_between_the_look_and_the_write_stays() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        source.AfterLook = () => source.Page.Does("page.values.currentTime = 900");
        StaTestThread.PumpFor(150);

        source.Expect(900, 1.5);
        Assert.Equal([$"{A} playbackRate=1.5"], source.Page.Writes);
    });

    [Fact]
    public void A_jump_between_the_write_and_the_next_look_stays() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.AdEnds();

        source.AfterWrite = () => source.Page.Does("page.values.currentTime = 900");
        StaTestThread.PumpFor(150);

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
        StaTestThread.PumpFor(250);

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
        StaTestThread.PumpFor(150);

        source.Expect(200, stands);
    });

    [Fact]
    public void A_slider_that_was_let_go_picks_nothing_any_more() => StaTestThread.Invoke(() =>
    {
        var source = ThatBuffers();

        source.Page.Does("(page.input('pointerdown', ['input', '.ytp-settings-menu', '.ytp-popup']), page.input('pointerup', []), page.now += 1500, page.youTubeSetsSpeed(1.25))");
        Start(source);   // YouTube has started it at a speed of its own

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
