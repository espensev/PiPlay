using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class AutoPopoutPolicyTests
{
    private const string A = "aaaaaaaaaaa";
    private const string B = "bbbbbbbbbbb";

    [Theory]
    // enabled + playing + /watch + a new id + no active player => Pop
    [InlineData(true,  true,  true,  A,    null, false, AutoPopDecision.Pop)]
    [InlineData(true,  true,  true,  A,    B,    false, AutoPopDecision.Pop)]   // a different video re-pops
    // off => Skip
    [InlineData(false, true,  true,  A,    null, false, AutoPopDecision.Skip)]
    // not playing => Skip
    [InlineData(true,  false, true,  A,    null, false, AutoPopDecision.Skip)]
    // non-/watch surface (Shorts / embed) => Skip
    [InlineData(true,  true,  false, A,    null, false, AutoPopDecision.Skip)]
    // no resolvable video id => Skip
    [InlineData(true,  true,  true,  null, null, false, AutoPopDecision.Skip)]
    [InlineData(true,  true,  true,  "",   null, false, AutoPopDecision.Skip)]
    // a player is already open / a popout is in flight => Skip (single-player, ADR-0005)
    [InlineData(true,  true,  true,  A,    null, true,  AutoPopDecision.Skip)]
    // same id as last handled: return-resume, in-source pause/resume, or the just-enabled current => Skip
    [InlineData(true,  true,  true,  A,    A,    false, AutoPopDecision.Skip)]
    public void Decide_pops_only_a_new_watch_video_playing_with_no_active_player(
        bool autoEnabled, bool isPlaying, bool isWatchVideo,
        string? currentVideoId, string? lastHandledVideoId, bool popoutActive,
        AutoPopDecision expected)
    {
        Assert.Equal(expected, AutoPopoutPolicy.Decide(
            autoEnabled, State(playing: isPlaying, currentVideoId), isWatchVideo, currentVideoId, lastHandledVideoId, popoutActive));
    }

    [Theory]
    [InlineData(A,    B, AutoPopDecision.Skip)]   // someone picked B; the player still has A, and A's position
    [InlineData(B,    B, AutoPopDecision.Pop)]
    [InlineData(null, B, AutoPopDecision.Pop)]    // the player does not say: the address counts
    [InlineData(null, A, AutoPopDecision.Skip)]
    public void Decide_waits_until_the_player_has_the_video_of_the_address(
        string? inPlayer, string address, AutoPopDecision expected)
    {
        var state = State(playing: true, inPlayer) with { DocumentUrl = $"https://www.youtube.com/watch?v={address}" };

        Assert.Equal(expected, AutoPopoutPolicy.Decide(
            autoEnabled: true, state, isWatchVideo: true, currentVideoId: B, lastHandledVideoId: A, popoutActive: false));
    }

    [Fact]
    public void Decide_waits_until_something_has_played() =>
        Assert.Equal(AutoPopDecision.Skip, AutoPopoutPolicy.Decide(
            autoEnabled: true, State(playing: true, A) with { HasPlayed = false }, isWatchVideo: true, currentVideoId: A,
            lastHandledVideoId: null, popoutActive: false));

    [Fact]
    public void Decide_skips_a_page_without_a_readable_video() =>
        Assert.Equal(AutoPopDecision.Skip, AutoPopoutPolicy.Decide(
            autoEnabled: true, state: null, isWatchVideo: true, currentVideoId: A, lastHandledVideoId: null, popoutActive: false));

    private static PlayerState State(bool playing, string? videoId) =>
        new(CurrentTime: 201, Paused: !playing, Duration: 635, Volume: 1, Muted: false, PlaybackRate: 1) { VideoId = videoId, HasPlayed = true };

    [Theory]
    [InlineData(true,  true,  A,    null, false, true)]
    [InlineData(true,  true,  A,    B,    false, true)]
    [InlineData(false, true,  A,    null, false, false)]
    [InlineData(true,  false, A,    null, false, false)]
    [InlineData(true,  true,  null, null, false, false)]
    [InlineData(true,  true,  "",   null, false, false)]
    [InlineData(true,  true,  A,    A,    false, false)]
    [InlineData(true,  true,  A,    null, true,  false)]
    public void NeedsPlayerState_rejects_skip_cases_before_the_WebView_probe(
        bool autoEnabled, bool isWatchVideo, string? currentVideoId,
        string? lastHandledVideoId, bool popoutActive, bool expected)
    {
        Assert.Equal(expected, AutoPopoutPolicy.NeedsPlayerState(
            autoEnabled, isWatchVideo, currentVideoId, lastHandledVideoId, popoutActive));
    }
}
