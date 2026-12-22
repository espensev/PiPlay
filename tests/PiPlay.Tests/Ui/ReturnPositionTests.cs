using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// The position PiPlay takes back to the main window belongs to the video that YouTube's player had loaded
/// (spec 14). YouTube changes its address first; until the player follows, a read shows the video before.
/// </summary>
public class ReturnPositionTests
{
    private const string A = "AAAAAAAAAAA";
    private const string B = "BBBBBBBBBBB";
    private const string Mix = "RDAAAAAAAAAAA";

    private static string Watch(string id, string? list = null) =>
        $"https://www.youtube.com/watch?v={id}{(list is null ? "" : $"&list={list}")}";

    private static PlayerState Sample(string address, string? inPlayer, int? seconds, bool paused = false,
        double volume = 0.4, double? rate = 1.5, bool played = true) =>
        new(seconds, paused, Duration: 635, volume, Muted: false, rate)
        {
            DocumentUrl = address,
            VideoId = inPlayer,
            HasPlayed = played,
        };

    /// <summary>A Popout that has played A for 200 seconds.</summary>
    private static PlayerWindow PopoutOnA(bool paused = false, string? list = null)
    {
        var popout = new PlayerWindow(null!, Watch(A, list), false, null, 960, 540,
            fallbackTarget: new YouTubeTarget { VideoId = A, PlaylistId = list });
        popout.ApplyReturnPlaybackState(Sample(Watch(A, list), A, 200, paused), Watch(A, list));
        Assert.Equal(200, popout.ReturnSecondsForTests);
        return popout;
    }

    private static PlayerReturnState Close(PlayerWindow popout) =>
        popout.CaptureReturnStateNowAsync().GetAwaiter().GetResult();

    private static MainWindow Return(PlayerReturnState state, bool wasPlaying = true, bool fromPlaylistPage = false)
    {
        var main = new MainWindow();
        main.SeedPopoutReturnForTests(fromPlaylistPage ? null : A, wasPlaying, sourceVolumeAtPopout: 1,
            popoutLaunchedWithoutVideo: fromPlaylistPage);
        main.ApplyReturnActionAsync(state).GetAwaiter().GetResult();
        return main;
    }

    [Fact]
    public void Another_video_starts_without_the_position_of_the_one_before() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA(paused: true);

        popout.TrackReturnIdentity(Watch(B));   // someone picked B, and closes the Popout at once
        var state = Close(popout);

        Assert.Equal(B, state.VideoId);
        Assert.Null(state.LastKnownSeconds);
        Assert.Null(state.Paused);
        var main = Return(state);
        Assert.Equal(Watch(B), main.PendingUrlForTests);
        Assert.False(main.PendingReturnReplayForTests!.Paused);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_video_opened_in_the_Popout_comes_back_playing_whatever_the_first_one_did(bool fromPlaylistPage) =>
        StaTestThread.Invoke(() =>
        {
            var popout = PopoutOnA();
            popout.TrackReturnIdentity(Watch(B));   // B is not loaded yet, so nobody knows about a pause

            var main = Return(Close(popout), wasPlaying: false, fromPlaylistPage);

            Assert.False(main.PendingReturnReplayForTests!.Paused);
        });

    [Theory]
    [InlineData(null)]
    [InlineData(Mix)]   // only the list is new
    public void A_video_that_was_paused_when_it_was_popped_out_stays_paused(string? list) => StaTestThread.Invoke(() =>
    {
        var popout = new PlayerWindow(null!, Watch(A), false, null, 960, 540,
            fallbackTarget: new YouTubeTarget { VideoId = A });
        popout.TrackReturnIdentity(Watch(A, list));

        var main = Return(Close(popout), wasPlaying: false);

        if (list is null) Assert.Equal(ReturnAction.None, main.LastReturnActionForTests);
        else Assert.True(main.PendingReturnReplayForTests!.Paused);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // a link that asks for a new window loads a page of its own
    public void Sound_and_speed_stay_as_they_were_set_in_the_Popout(bool newPage) => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();

        if (newPage) Assert.True(popout.TryRetargetForNewWindow(Watch(B)));
        else popout.TrackReturnIdentity(Watch(B));
        var replay = Return(Close(popout)).PendingReturnReplayForTests!;

        Assert.Equal((0.4, false, 1.5), (replay.Volume, replay.Muted, replay.PlaybackRate));
        Assert.Null(replay.LastKnownSeconds);
        Assert.False(replay.Paused);
    });

    [Fact]
    public void A_read_that_still_shows_the_video_before_gives_no_position() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();

        // The page is at B, the player goes on with A for a moment.
        popout.ApplyReturnPlaybackState(Sample(Watch(B), inPlayer: A, 201, paused: true, volume: 0.2), Watch(B));
        var state = Close(popout);
        Assert.Equal(B, state.VideoId);
        Assert.Null(state.LastKnownSeconds);
        Assert.Null(state.Paused);
        Assert.Equal(0.2, state.Volume);

        popout.ApplyReturnPlaybackState(Sample(Watch(B), inPlayer: B, 0), Watch(B));
        Assert.Equal(0, Close(popout).LastKnownSeconds);
        Assert.False(Close(popout).Paused);
    });

    [Fact]
    public void A_late_read_of_the_page_before_changes_nothing() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();
        popout.ApplyReturnPlaybackState(Sample(Watch(B), B, 3), Watch(B));

        popout.ApplyReturnPlaybackState(Sample(Watch(A), A, 201), Watch(B));

        var state = Close(popout);
        Assert.Equal((B, 3), (state.VideoId, state.LastKnownSeconds));
    });

    [Fact]
    public void Without_the_players_word_the_address_counts() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();

        popout.ApplyReturnPlaybackState(Sample(Watch(B), inPlayer: null, 5), Watch(B));

        var state = Close(popout);
        Assert.Equal((B, 5), (state.VideoId, state.LastKnownSeconds));
    });

    [Theory]
    [InlineData("&t=17s", null)]
    [InlineData("&list=RDAAAAAAAAAAA&start_radio=1", Mix)]
    public void The_same_video_at_another_address_keeps_its_position(string more, string? list) => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA(paused: true);

        popout.TrackReturnIdentity(Watch(A) + more);

        var state = Close(popout);
        Assert.Equal((A, list, 200, true), (state.VideoId, state.PlaylistId, state.LastKnownSeconds, state.Paused));
    });

    [Fact]
    public void An_ad_does_not_hide_where_the_video_stood() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();

        // The player does not say where the video stands: the last answer holds.
        popout.ApplyReturnPlaybackState(Sample(Watch(A), A, seconds: null, volume: 0.2, rate: null), Watch(A));

        var state = Close(popout);
        Assert.Equal((200, 0.2, 1.5), (state.LastKnownSeconds, state.Volume, state.PlaybackRate));
        var main = Return(state);
        Assert.Equal(ReturnAction.SeekAndPlay, main.LastReturnActionForTests);
        Assert.Contains("v.currentTime = 200;", main.LastSeekScriptForTests);
    });

    [Fact]
    public void A_Popout_that_came_up_playing_never_undoes_a_pause() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();

        Assert.False(popout.TakePlayNudge(Sample(Watch(A), A, 200)));
        Assert.False(popout.TakePlayNudge(Sample(Watch(A), A, 201, paused: true)));   // someone paused it
    });

    [Fact]
    public void How_long_an_address_has_been_shown_counts_from_when_it_changed() => StaTestThread.Invoke(() =>
    {
        var main = new MainWindow();
        main.SourceAddressChangedForTests(Watch(A));
        var since = main.SourceAddressSinceForTests;
        Assert.NotEqual(0, since);

        Thread.Sleep(50);   // more than one step of the clock
        main.SourceAddressChangedForTests(Watch(A));   // YouTube reports the same one again
        Assert.Equal(since, main.SourceAddressSinceForTests);

        main.SourceAddressChangedForTests(Watch(B));
        Assert.True(main.SourceAddressSinceForTests > since);
    });

    [Fact]
    public void A_pause_before_the_first_look_holds_too() => StaTestThread.Invoke(() =>
    {
        // PiPlay looks for the first time when the page has loaded, up to three seconds after it plays.
        var popout = PopoutOnA();

        Assert.False(popout.TakePlayNudge(Sample(Watch(A), A, 2, paused: true)));
    });

    [Fact]
    public void A_video_that_gives_up_before_it_has_played_is_started() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();

        Assert.False(popout.TakePlayNudge(Sample(Watch(A), A, null, played: false)));   // still loading
        Assert.True(popout.TakePlayNudge(Sample(Watch(A), A, 0, paused: true, played: false)));
        Assert.False(popout.TakePlayNudge(Sample(Watch(A), A, 0, paused: true, played: false)));
    });

    [Fact]
    public void A_Popout_that_came_up_paused_is_started_once_per_page() => StaTestThread.Invoke(() =>
    {
        var popout = PopoutOnA();
        var paused = Sample(Watch(A), A, 200, paused: true, played: false);

        Assert.True(popout.TakePlayNudge(paused));
        Assert.False(popout.TakePlayNudge(paused));

        Assert.True(popout.TryRetargetForNewWindow(Watch(B)));
        Assert.True(popout.TakePlayNudge(paused));
    });

    [Fact]
    public void A_Popout_opened_from_a_paused_video_is_not_started() => StaTestThread.Invoke(() =>
    {
        var popout = new PlayerWindow(null!, Watch(A), false, null, 960, 540, nudgePlayOnInitialPause: false);

        Assert.False(popout.TakePlayNudge(Sample(Watch(A), A, 200, paused: true, played: false)));
    });

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=AAAAAAAAAAA", true)]
    [InlineData("https://www.youtube.com/shorts/AAAAAAAAAAA", true)]
    [InlineData("https://www.youtube.com/live/AAAAAAAAAAA", true)]
    [InlineData("https://www.youtube.com/playlist?list=PL0123456789", false)]
    [InlineData("https://www.youtube.com/shorts", false)]
    [InlineData("https://www.youtube.com/@review", false)]
    [InlineData("https://accounts.google.com/signin?v=AAAAAAAAAAA", false)]
    [InlineData("about:blank", false)]
    [InlineData(null, false)]
    public void The_Popout_reads_the_position_wherever_the_address_names_a_video(string? address, bool reads) =>
        Assert.Equal(reads, PlayerWindow.NamesVideo(address));

    [Fact]
    public void A_Short_opened_in_the_Popout_returns_at_its_own_position() => StaTestThread.Invoke(() =>
    {
        const string shorts = "https://www.youtube.com/shorts/" + B;
        var popout = PopoutOnA();

        popout.TrackReturnIdentity(shorts);
        Assert.Null(popout.ReturnSecondsForTests);
        popout.ApplyReturnPlaybackState(Sample(shorts, inPlayer: B, 6), shorts);

        Assert.Equal(Watch(B) + "&t=6s", Return(Close(popout)).PendingUrlForTests);
    });
}
