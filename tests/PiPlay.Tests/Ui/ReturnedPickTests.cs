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
    private static Source ThatLoadsB()
    {
        var source = new Source { LoadsSlowly = true };
        source.PopOut();
        source.BringBack(at: 200, video: B);
        Assert.Equal($"{Watch}{B}&t=200s", source.Opened);
        source.StartsLoading(B);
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
