using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class YouTubeUrlHelperTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/v/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    public void Parses_video_id_from_common_url_shapes(string url, string expectedId)
    {
        Assert.True(YouTubeUrlHelper.TryParse(url, out var target));
        Assert.Equal(expectedId, target.VideoId);
    }

    [Fact]
    public void Parses_watch_with_playlist_and_timestamp()
    {
        Assert.True(YouTubeUrlHelper.TryParse(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL1234567890&t=123s", out var t));
        Assert.Equal("dQw4w9WgXcQ", t.VideoId);
        Assert.Equal("PL1234567890", t.PlaylistId);
        Assert.Equal(123, t.StartSeconds);
        Assert.Null(t.FallbackReason);
    }

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLabc")]
    [InlineData("https://www.youtube.com/watch?list=PLabc")]
    [InlineData("https://www.youtube.com/embed/videoseries?list=PLabc")]
    [InlineData("https://youtu.be/?list=PLabc")]
    public void Parses_playlist_only_page(string url)
    {
        Assert.True(YouTubeUrlHelper.TryParse(url, out var t));
        Assert.True(t.IsPlaylistOnly);
        Assert.Equal("PLabc", t.PlaylistId);
        Assert.Null(t.VideoId);
    }

    [Fact]
    public void Playlist_url_with_invalid_list_id_is_rejected_and_not_marked_playlist_only()
    {
        Assert.False(YouTubeUrlHelper.TryParse("https://www.youtube.com/playlist?list=a", out var t));
        Assert.False(t.IsPlaylistOnly);
        Assert.Null(t.PlaylistId);
    }

    [Theory]
    [InlineData("x%26t%3D9999")]   // decoded '&'/'=' must never re-enter a built URL
    [InlineData("PL%20abc")]       // embedded space
    [InlineData("a")]              // too short to be a real list id
    public void Malformed_playlist_id_is_dropped_with_a_note_but_the_video_survives(string list)
    {
        Assert.True(YouTubeUrlHelper.TryParse(
            $"https://www.youtube.com/watch?v=dQw4w9WgXcQ&list={list}", out var t));
        Assert.Equal("dQw4w9WgXcQ", t.VideoId);
        Assert.Null(t.PlaylistId);
        // The user pasted a playlist link and got a single video: say so (Q-6 non-blocking note)
        // instead of the pre-2026-08 silent drop.
        Assert.False(string.IsNullOrEmpty(t.FallbackReason));
        Assert.DoesNotContain("%", YouTubeUrlHelper.BuildWatchUrl(t));
        Assert.DoesNotContain("list", YouTubeUrlHelper.BuildWatchUrl(t));
    }

    [Fact]
    public void Mix_radio_list_is_kept_and_carried_to_the_watch_url()
    {
        // list=RD... queues play natively on the full watch page, so Normal popouts carry them
        // like any playlist (docs/PiPlay_Product_Engineering_Spec.md §22.1). The old parse-time drop is gone.
        Assert.True(YouTubeUrlHelper.TryParse(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ", out var t));
        Assert.Equal("dQw4w9WgXcQ", t.VideoId);
        Assert.Equal("RDdQw4w9WgXcQ", t.PlaylistId);
        Assert.Null(t.FallbackReason);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ",
            YouTubeUrlHelper.BuildWatchUrl(t));
    }

    [Fact]
    public void Shell_url_omits_auto_generated_lists()
    {
        // The IFrame API cannot load auto-generated (RD) lists, so the compact shell degrades to
        // the single video exactly where the limitation lives; regular lists are still carried.
        var mix = new PiPlay.Models.YouTubeTarget { VideoId = "dQw4w9WgXcQ", PlaylistId = "RDdQw4w9WgXcQ" };
        var shellMix = YouTubeUrlHelper.BuildShellUrl(mix, null, "https://piplay.local/player.html");
        Assert.DoesNotContain("list=", shellMix);
        Assert.Contains("v=dQw4w9WgXcQ", shellMix);

        var playlist = new PiPlay.Models.YouTubeTarget { VideoId = "dQw4w9WgXcQ", PlaylistId = "PLabc" };
        Assert.Contains("list=PLabc",
            YouTubeUrlHelper.BuildShellUrl(playlist, null, "https://piplay.local/player.html"));
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("90s", 90)]
    [InlineData("1m30s", 90)]
    [InlineData("1h2m3s", 3723)]
    [InlineData("0", 0)]
    public void Parses_timestamp_formats(string value, int expected)
    {
        Assert.Equal(expected, YouTubeUrlHelper.ParseTime(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://evil.test@youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("evil.test@youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/")]
    public void Rejects_unsupported_input(string url)
    {
        Assert.False(YouTubeUrlHelper.TryParse(url, out _));
    }

    [Fact]
    public void Builds_watch_url_with_timestamp_and_playlist()
    {
        var target = new PiPlay.Models.YouTubeTarget
        {
            VideoId = "dQw4w9WgXcQ",
            PlaylistId = "PLabc",
        };
        var url = YouTubeUrlHelper.BuildWatchUrl(target, 42);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLabc&t=42s", url);
    }

    [Fact]
    public void Builds_watch_url_omits_zero_timestamp()
    {
        var target = new PiPlay.Models.YouTubeTarget { VideoId = "dQw4w9WgXcQ" };
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", YouTubeUrlHelper.BuildWatchUrl(target, 0));
    }

    // --- Gap cases surfaced by the spec-conformance review ---

    [Fact]
    public void Parses_youtu_be_with_list_and_timestamp()
    {
        Assert.True(YouTubeUrlHelper.TryParse("https://youtu.be/dQw4w9WgXcQ?list=PLabc&t=1m", out var t));
        Assert.Equal("dQw4w9WgXcQ", t.VideoId);
        Assert.Equal("PLabc", t.PlaylistId);
        Assert.Equal(60, t.StartSeconds);
    }

    [Fact]
    public void Parses_watch_with_start_param_alias()
    {
        Assert.True(YouTubeUrlHelper.TryParse("https://www.youtube.com/watch?v=dQw4w9WgXcQ&start=45", out var t));
        Assert.Equal(45, t.StartSeconds);
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("99999999999h")]   // 11-digit hours: int.Parse used to THROW OverflowException
    [InlineData("999999999h")]     // 9-digit hours: int.Parse succeeded but the sum silently overflowed
    [InlineData("9999999999")]     // plain seconds past int range
    public void ParseTime_rejects_garbage_negatives_and_out_of_range(string value)
    {
        Assert.Null(YouTubeUrlHelper.ParseTime(value));
    }

    [Fact]
    public void TryParse_keeps_video_when_timestamp_is_out_of_range()
    {
        // A real link carrying an out-of-range t= must degrade to "no offset" and still navigate -
        // never throw into the generic crash dialog (spec 17: broken URLs fail gracefully).
        Assert.True(YouTubeUrlHelper.TryParse(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=99999999999h", out var t));
        Assert.Equal("dQw4w9WgXcQ", t.VideoId);
        Assert.Null(t.StartSeconds);
    }

    [Fact]
    public void Builds_watch_url_for_playlist_only_target()
    {
        var t = new PiPlay.Models.YouTubeTarget { PlaylistId = "PLabc", IsPlaylistOnly = true };
        Assert.Equal("https://www.youtube.com/playlist?list=PLabc", YouTubeUrlHelper.BuildWatchUrl(t));
    }

    // --- Compact shell URL (spec 10.3): only non-sensitive target params on the shell base ---

    [Fact]
    public void Builds_shell_url_with_only_nonsensitive_target_params()
    {
        var t = new PiPlay.Models.YouTubeTarget { VideoId = "dQw4w9WgXcQ", PlaylistId = "PLabc" };
        Assert.Equal(
            "https://piplay.local/player.html?v=dQw4w9WgXcQ&list=PLabc&start=42",
            YouTubeUrlHelper.BuildShellUrl(t, 42, "https://piplay.local/player.html"));
    }

    [Fact]
    public void Shell_url_omits_zero_start_and_absent_playlist()
    {
        var t = new PiPlay.Models.YouTubeTarget { VideoId = "dQw4w9WgXcQ" };
        Assert.Equal(
            "https://piplay.local/player.html?v=dQw4w9WgXcQ",
            YouTubeUrlHelper.BuildShellUrl(t, 0, "https://piplay.local/player.html"));
    }

    [Fact]
    public void Shell_url_with_no_target_is_the_bare_base()
    {
        Assert.Equal(
            "https://piplay.local/player.html",
            YouTubeUrlHelper.BuildShellUrl(new PiPlay.Models.YouTubeTarget(), null, "https://piplay.local/player.html"));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", true)]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ&t=30s", true)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", true)]            // share link is a watch video
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", false)]  // Shorts must not pop
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ", false)]
    [InlineData("https://www.youtube.com/playlist?list=PLabc", false)]
    [InlineData("https://www.youtube.com/results?search_query=lofi", false)]
    [InlineData("https://www.youtube.com/", false)]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ", false)]  // not a YouTube host
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsWatchUrl_is_true_only_for_watch_pages_and_share_links(string? url, bool expected)
    {
        Assert.Equal(expected, YouTubeUrlHelper.IsWatchUrl(url));
    }

    [Fact]
    public void Start_radio_and_index_survive_watch_roundtrip()
    {
        Assert.True(YouTubeUrlHelper.TryParse(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ&start_radio=1&index=4",
            out var target));
        Assert.True(target.StartRadio);
        Assert.Equal(4, target.PlaylistIndex);
        Assert.Equal(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ&index=4&start_radio=1",
            YouTubeUrlHelper.BuildWatchUrl(target));
    }

    [Theory]
    [InlineData("https://www.youtube.com/", true)]
    [InlineData("https://music.youtube.com/library/playlists", true)]
    [InlineData("https://www.youtube.com/@SomeCreator", true)]
    [InlineData("https://www.youtube.com/results?search_query=lofi", true)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", true)]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSupportedProfileUrl_allows_first_party_youtube_pages_only(string? url, bool expected)
    {
        Assert.Equal(expected, YouTubeUrlHelper.IsSupportedProfileUrl(url, out _));
    }
}
