using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class PopoutTargetResolverTests
{
    [Fact]
    public void Current_source_video_wins_over_a_stale_spa_canonical()
    {
        var target = PopoutTargetResolver.Resolve(
            "https://www.youtube.com/watch?v=BBBBBBBBBBB",
            "AAAAAAAAAAA",
            "https://www.youtube.com/watch?v=AAAAAAAAAAA");

        Assert.NotNull(target);
        Assert.Equal("BBBBBBBBBBB", target!.VideoId);
    }

    [Fact]
    public void Under_an_address_without_a_video_the_player_knows_better_than_the_canonical_link()
    {
        // YouTube Music after Next, with the player page closed: the canonical link is a song behind.
        var target = PopoutTargetResolver.Resolve(
            "https://music.youtube.com/",
            "BBBBBBBBBBB",
            "https://music.youtube.com/watch?v=AAAAAAAAAAA");

        Assert.Equal("BBBBBBBBBBB", target!.VideoId);
        Assert.True(PopoutLaunchPolicy.IsLaunchableTarget(target));
        Assert.Equal(42, PopoutTargetResolver.ResolveLaunchSeconds(target, Source(42, inPlayer: "BBBBBBBBBBB")));
    }

    [Fact]
    public void Canonical_is_the_fallback_when_current_source_has_no_playable_target()
    {
        var target = PopoutTargetResolver.Resolve(
            "https://www.youtube.com/",
            null,
            "https://www.youtube.com/watch?v=AAAAAAAAAAA");

        Assert.NotNull(target);
        Assert.Equal("AAAAAAAAAAA", target!.VideoId);
    }

    [Fact]
    public void Source_playlist_fallback_is_preserved_when_neither_surface_has_a_video()
    {
        var target = PopoutTargetResolver.Resolve(
            "https://www.youtube.com/",
            null,
            "https://www.youtube.com/playlist?list=PLabc");

        Assert.NotNull(target);
        Assert.True(target!.IsPlaylistOnly);
        Assert.Equal("PLabc", target.PlaylistId);

        Assert.Null(PopoutTargetResolver.Resolve(
            "https://www.youtube.com/",
            null,
            "https://www.youtube.com/"));
    }

    [Fact]
    public void Current_source_playlist_wins_over_a_stale_spa_canonical_video()
    {
        var target = PopoutTargetResolver.Resolve(
            "https://www.youtube.com/playlist?list=PLabc",
            "AAAAAAAAAAA",
            "https://www.youtube.com/watch?v=AAAAAAAAAAA");

        Assert.NotNull(target);
        Assert.True(target!.IsPlaylistOnly);
        Assert.Null(target.VideoId);
        Assert.Equal("PLabc", target.PlaylistId);
    }

    // --- Which pages have a video to pop out ---

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=AAAAAAAAAAA")]
    [InlineData("https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLabc")]
    [InlineData("https://m.youtube.com/watch?v=AAAAAAAAAAA")]
    [InlineData("https://www.youtube.com/shorts/AAAAAAAAAAA")]
    [InlineData("https://www.youtube.com/live/AAAAAAAAAAA")]
    [InlineData("https://youtu.be/AAAAAAAAAAA")]
    [InlineData("https://www.youtube.com/playlist?list=PLabc")]
    // These play a video their address does not name.
    [InlineData("https://www.youtube.com/@name/live")]
    [InlineData("https://www.youtube.com/@name/live/?si=x")]
    [InlineData("https://www.youtube.com/channel/UCabc/live")]
    [InlineData("https://WWW.YouTube.com/c/name/live")]
    [InlineData("https://www.youtube.com/clip/UgkxAbc")]
    [InlineData("https://www.youtube.com/clip/UgkxAbc?themeRefresh=1")]
    [InlineData("https://music.youtube.com/explore")]
    [InlineData("https://music.youtube.com/")]
    public void A_page_that_plays_something_can_be_popped_out(string address) =>
        Assert.True(PopoutTargetResolver.HasVideo(address));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("about:blank")]
    [InlineData("lofi live")]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://www.youtube.com/?app=desktop")]
    [InlineData("https://www.youtube.com/watch")]
    [InlineData("https://www.youtube.com/watch?v=tooshort")]
    [InlineData("https://www.youtube.com/results?search_query=live")]
    [InlineData("https://www.youtube.com/@name")]
    [InlineData("https://www.youtube.com/@name/videos")]
    [InlineData("https://www.youtube.com/@live")]
    [InlineData("https://www.youtube.com/channel/UCabc/streams")]
    [InlineData("https://www.youtube.com/feed/subscriptions")]
    [InlineData("https://www.youtube.com/feed/live")]
    [InlineData("https://www.youtube.com/hashtag/live")]
    [InlineData("https://www.youtube.com/live")]
    [InlineData("https://www.youtube.com/clip")]
    [InlineData("https://www.youtube.com/@clip/UgkxAbc")]
    [InlineData("https://www.youtube.com/@name/Live")]   // YouTube shows the channel
    [InlineData("https://accounts.google.com/signin/live")]
    [InlineData("https://example.com/@name/live")]
    [InlineData("https://example.com/clip/UgkxAbc")]
    [InlineData("ftp://www.youtube.com/@name/live")]
    public void A_page_that_plays_nothing_cannot(string? address) =>
        Assert.False(PopoutTargetResolver.HasVideo(address));

    // --- Playlist-only launches start the page's first playable item (spec 13.1 / 22.1) ---

    [Fact]
    public void A_playlist_only_target_adopts_the_first_items_video_id_and_keeps_its_own_list()
    {
        var target = PopoutTargetResolver.WithFirstPlaylistItem(
            Target("https://www.youtube.com/playlist?list=PLabc"),
            "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLabc&index=1");

        Assert.Equal("AAAAAAAAAAA", target.VideoId);
        Assert.Equal("PLabc", target.PlaylistId);
        Assert.True(target.IsPlaylistOnly);
    }

    [Fact]
    public void A_first_item_from_another_list_cannot_supply_a_queue_position()
    {
        var target = PopoutTargetResolver.WithFirstPlaylistItem(
            Target("https://www.youtube.com/playlist?list=PLabc&index=3"),
            "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLother&index=7");

        Assert.Equal("PLabc", target.PlaylistId);
        Assert.Null(target.PlaylistIndex);
    }

    [Fact]
    public void An_adopted_first_item_never_inherits_a_playlist_or_miniplayer_timestamp()
    {
        var target = PopoutTargetResolver.WithFirstPlaylistItem(
            Target("https://www.youtube.com/playlist?list=PLabc&t=91s"),
            "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLabc&index=1&t=17s");

        var launchSeconds = PopoutTargetResolver.ResolveLaunchSeconds(target, Source(42));

        Assert.Null(target.StartSeconds);
        Assert.Null(launchSeconds);
        Assert.Equal(
            "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLabc&index=1",
            YouTubeUrlHelper.BuildWatchUrl(target, launchSeconds));
    }

    [Theory]
    [InlineData(0, 7435)]
    [InlineData(1, 1)]
    [InlineData(165, 165)]
    [InlineData(999, 999)]
    [InlineData(1000, 1000)]
    [InlineData(1001, 1001)]
    public void Only_the_first_second_of_a_played_stream_opens_at_the_known_live_edge(int second, int expected)
    {
        var target = Target("https://www.youtube.com/watch?v=AAAAAAAAAAA&t=17s");
        var stream = Source(second, inPlayer: "AAAAAAAAAAA") with { IsLive = true, LiveEdge = 7435, HasPlayed = true };
        Assert.Equal(expected, PopoutTargetResolver.ResolveLaunchSeconds(target, stream));
        Assert.Equal(second, PopoutTargetResolver.ResolveLaunchSeconds(target, stream with { LiveEdge = null }));
        Assert.Equal(second, PopoutTargetResolver.ResolveLaunchSeconds(target, stream with { IsLive = false }));
        Assert.Equal(17, PopoutTargetResolver.ResolveLaunchSeconds(target, stream with { VideoId = "BBBBBBBBBBB" }));
        Assert.Equal(second, stream.CurrentTime);
    }

    [Fact]
    public void An_ordinary_video_prefers_the_live_source_timestamp_then_its_url_timestamp()
    {
        var target = Target("https://www.youtube.com/watch?v=AAAAAAAAAAA&t=17s");

        Assert.Equal(17, PopoutTargetResolver.ResolveLaunchSeconds(target, Source(42)));   // no ID in the player
        Assert.Equal(42, PopoutTargetResolver.ResolveLaunchSeconds(target, Source(42, inPlayer: "AAAAAAAAAAA")));
        Assert.Equal(17, PopoutTargetResolver.ResolveLaunchSeconds(target, Source(null)));   // an ad, and the player does not say
        Assert.Equal(17, PopoutTargetResolver.ResolveLaunchSeconds(target, source: null));
    }

    [Theory]
    [InlineData("BBBBBBBBBBB", "AAAAAAAAAAA")]   // the address has moved on, the player has not
    [InlineData(null, "BBBBBBBBBBB")]            // read before the address moved on
    public void The_time_of_the_video_before_is_not_used(string? inPlayer, string address)
    {
        var source = Source(200, inPlayer, address);

        Assert.Null(PopoutTargetResolver.ResolveLaunchSeconds(Target("https://www.youtube.com/watch?v=AAAAAAAAAAA"), source));
        Assert.Equal(17, PopoutTargetResolver.ResolveLaunchSeconds(Target("https://www.youtube.com/watch?v=AAAAAAAAAAA&t=17s"), source));
    }

    [Theory]
    [InlineData(false, "AAAAAAAAAAA", true)]
    [InlineData(true, "AAAAAAAAAAA", false)]
    [InlineData(true, null, false)]
    [InlineData(true, "BBBBBBBBBBB", true)]    // that is the video before; the one just picked starts by itself
    public void The_pause_of_the_video_before_is_not_this_ones(bool paused, string? inPlayer, bool playing) =>
        Assert.Equal(playing, PopoutTargetResolver.IsPlaying(
            Target("https://www.youtube.com/watch?v=AAAAAAAAAAA"), Source(200, inPlayer, paused: paused)));

    [Fact]
    public void A_playlist_page_or_a_page_without_a_video_plays_only_what_it_plays()
    {
        var playlist = Target("https://www.youtube.com/playlist?list=PLabc");

        Assert.False(PopoutTargetResolver.IsPlaying(playlist, Source(200, "BBBBBBBBBBB", paused: true)));
        Assert.True(PopoutTargetResolver.IsPlaying(playlist, Source(200, "BBBBBBBBBBB")));
        Assert.False(PopoutTargetResolver.IsPlaying(Target("https://www.youtube.com/watch?v=AAAAAAAAAAA"), source: null));
    }

    private static PlayerState Source(
        int? seconds, string? inPlayer = null, string address = "AAAAAAAAAAA", bool paused = false) =>
        new(seconds, paused, Duration: 635, Volume: 1, Muted: false, PlaybackRate: 1)
        {
            VideoId = inPlayer,
            DocumentUrl = $"https://www.youtube.com/watch?v={address}",
        };

    /// <summary>
    /// The link is page-provided (DOM read), so only the charset-validated video id may be adopted.
    /// A link into ANOTHER list must not swap the playlist the user chose to launch.
    /// </summary>
    [Fact]
    public void A_first_item_link_into_another_list_cannot_swap_the_launched_playlist()
    {
        var target = PopoutTargetResolver.WithFirstPlaylistItem(
            Target("https://www.youtube.com/playlist?list=PLabc"),
            "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLother");

        Assert.Equal("AAAAAAAAAAA", target.VideoId);
        Assert.Equal("PLabc", target.PlaylistId);
    }

    /// <summary>
    /// A link that doesn't strictly parse to a YouTube video (off-host, malformed id, another
    /// browse page, or nothing rendered at all) leaves the target unchanged — the popout then
    /// degrades to the playlist page itself instead of trusting a page string.
    /// </summary>
    [Theory]
    [InlineData("https://evil.example.com/watch?v=AAAAAAAAAAA")]
    [InlineData("https://www.youtube.com/watch?v=tooshort")]
    [InlineData("https://www.youtube.com/playlist?list=PLother")]
    [InlineData("not a url")]
    [InlineData(null)]
    public void An_unparsable_first_item_link_leaves_the_playlist_target_unchanged(string? link)
    {
        var target = PopoutTargetResolver.WithFirstPlaylistItem(
            Target("https://www.youtube.com/playlist?list=PLabc"), link);

        Assert.Null(target.VideoId);
        Assert.Equal("PLabc", target.PlaylistId);
        Assert.True(target.IsPlaylistOnly);
    }

    [Fact]
    public void A_target_that_already_names_a_video_ignores_the_first_item_overlay()
    {
        var target = PopoutTargetResolver.WithFirstPlaylistItem(
            Target("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=PLabc"),
            "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLabc");

        Assert.Equal("BBBBBBBBBBB", target.VideoId);
        Assert.False(target.IsPlaylistOnly);
    }

    // --- The captured identity must not outlive the Source it was captured from ---

    /// <summary>
    /// The race this rule exists for: Auto reads the video id off the address, awaits a DOM read, and the
    /// SPA advances the Source in that window. Popping the captured video would put video A on screen
    /// while the Source sits on B — and, worse, latch A as the Source's video, so the return seeks the
    /// Source (on B) to A's timestamp.
    /// </summary>
    [Fact]
    public void A_captured_identity_is_abandoned_once_the_live_source_has_moved_on()
    {
        Assert.False(PopoutTargetResolver.CapturedTargetStillMatchesSource(
            Target("https://www.youtube.com/watch?v=AAAAAAAAAAA"),
            "https://www.youtube.com/watch?v=BBBBBBBBBBB"));
    }

    [Fact]
    public void A_captured_identity_stands_while_the_live_source_still_shows_it()
    {
        // Same video, different address shape (the SPA rewrites the URL with playlist/index params).
        Assert.True(PopoutTargetResolver.CapturedTargetStillMatchesSource(
            Target("https://www.youtube.com/watch?v=AAAAAAAAAAA"),
            "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLabc&index=2"));
    }

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLabc", true)]
    [InlineData("https://www.youtube.com/playlist?index=2&list=PLabc", true)]
    [InlineData("https://www.youtube.com/playlist?list=PLother", false)]
    [InlineData("https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PLabc", false)]
    [InlineData(null, false)]
    public void A_captured_playlist_stands_only_while_the_live_source_shows_the_same_playlist_page(
        string? liveSource,
        bool expected)
    {
        Assert.Equal(expected, PopoutTargetResolver.CapturedTargetStillMatchesSource(
            Target("https://www.youtube.com/playlist?list=PLabc"), liveSource));
    }

    /// <summary>
    /// An address with no video id is not evidence of a move. Pages whose URL hides the id are the whole
    /// reason the caller captured an identity instead of re-resolving, so treating "no id" as a move
    /// would silently disable Auto on exactly those pages.
    /// </summary>
    [Theory]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://www.youtube.com/playlist?list=PLabc")]
    [InlineData(null)]
    [InlineData("")]
    public void An_address_with_no_video_id_does_not_abandon_the_captured_identity(string? liveSource)
    {
        Assert.True(PopoutTargetResolver.CapturedTargetStillMatchesSource(
            Target("https://www.youtube.com/watch?v=AAAAAAAAAAA"), liveSource));
    }

    [Fact]
    public void There_is_nothing_to_honor_without_a_captured_video()
    {
        Assert.False(PopoutTargetResolver.CapturedTargetStillMatchesSource(
            null, "https://www.youtube.com/watch?v=AAAAAAAAAAA"));
        Assert.False(PopoutTargetResolver.CapturedTargetStillMatchesSource(
            new YouTubeTarget(), "https://www.youtube.com/watch?v=AAAAAAAAAAA"));
        Assert.False(PopoutTargetResolver.CapturedTargetStillMatchesSource(
            new YouTubeTarget { IsPlaylistOnly = true }, "https://www.youtube.com/playlist?list=PLabc"));
    }

    private static YouTubeTarget Target(string url)
    {
        Assert.True(YouTubeUrlHelper.TryParse(url, out var target));
        return target;
    }
}
