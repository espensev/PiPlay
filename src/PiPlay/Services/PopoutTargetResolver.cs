using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>
/// Selects the playback target for a Video Popout without letting a stale YouTube SPA canonical
/// replace the URL the Source Window is visibly on. Pure so the identity rule can be regression-tested
/// without WebView2.
/// </summary>
public static class PopoutTargetResolver
{
    internal static bool MatchesAddress(YouTubeTarget expected, string? uri) =>
        YouTubeUrlHelper.TryParse(uri, out var current) &&
        current.VideoId == expected.VideoId && current.PlaylistId == expected.PlaylistId;

    /// <param name="loadedVideoId">
    /// The video in the page's player. Where the address names none, it comes before the canonical link:
    /// on YouTube Music that one can be a song behind.
    /// </param>
    public static YouTubeTarget? Resolve(string? currentSource, string? loadedVideoId, string? canonical)
    {
        if (YouTubeUrlHelper.TryParse(currentSource, out var fromSource))
            return fromSource;

        if (loadedVideoId is not null) return new YouTubeTarget { VideoId = loadedVideoId };

        if (YouTubeUrlHelper.TryParse(canonical, out var fromCanonical))
            return fromCanonical;

        return null;
    }

    /// <summary>
    /// Whether the page at this address can have a video to pop out. A channel's live page and a clip
    /// play one without naming it, and YouTube Music keeps a song playing under any page.
    /// <see cref="Resolve"/> finds those through the player, or the canonical link.
    /// </summary>
    public static bool HasVideo(string? address)
    {
        if (YouTubeUrlHelper.TryParse(address, out var target)) return PopoutLaunchPolicy.IsLaunchableTarget(target);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !NavigationPolicy.IsYouTubeHost(uri.Host.ToLowerInvariant()))
            return false;
        if (uri.Host.Equals("music.youtube.com", StringComparison.OrdinalIgnoreCase)) return true;

        // A hashtag or a feed can be called "live" too. Those pages list videos and play none.
        return uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            is [not ("hashtag" or "feed"), .., "live"] or ["clip", _];
    }

    /// <summary>
    /// Overlay the first playable item read off a playlist browse page onto a playlist-only target
    /// (spec 13.1: a playlist-only launch starts a playable item). Only the item's video id is
    /// adopted — the target keeps its own playlist id, so a page-provided link pointing into another
    /// list (or anywhere else) can at worst start a different first video, never redirect the launch.
    /// The id itself is charset-validated by <see cref="YouTubeUrlHelper.TryParse"/>; the raw link is
    /// never navigated. Returns the target unchanged when it is not playlist-only, already has a
    /// video, or the link doesn't parse to a video — the popout then degrades to the playlist page.
    /// </summary>
    public static YouTubeTarget WithFirstPlaylistItem(YouTubeTarget target, string? firstItemUrl)
    {
        if (!target.IsPlaylistOnly || !string.IsNullOrEmpty(target.VideoId)) return target;
        if (!YouTubeUrlHelper.TryParse(firstItemUrl, out var item) || string.IsNullOrEmpty(item.VideoId))
            return target;

        return new YouTubeTarget
        {
            VideoId = item.VideoId,
            PlaylistId = target.PlaylistId,
            PlaylistIndex = item.PlaylistId == target.PlaylistId ? item.PlaylistIndex : null,
            // The playlist page did not show this video. Its own URL timestamp (if any) belongs to
            // neither the adopted first item nor a miniplayer/preview that happened to be present.
            StartSeconds = null,
            IsPlaylistOnly = true,
            FallbackReason = target.FallbackReason,
        };
    }

    /// <summary>The playlist page can finish navigation before YouTube mounts its first row.</summary>
    internal static async Task<YouTubeTarget?> ReadFirstPlaylistTargetAsync(YouTubeTarget playlist,
        Func<Task<string?>> readFirstItem, Func<bool> current)
    {
        for (int attempt = 0; attempt < 12 && current(); attempt++)
        {
            var url = await readFirstItem();
            if (!current()) return null;
            var target = WithFirstPlaylistItem(playlist, url);
            if (target.VideoId is not null) return target;
            if (attempt < 11) await Task.Delay(150);
        }
        return current() ? playlist : null;
    }

    /// <summary>
    /// Chooses the initial Popout timestamp. A playlist-only page may expose an unrelated video
    /// element through a miniplayer or preview, so neither that DOM timestamp nor a timestamp on the
    /// playlist URL may be applied to the first item adopted for launch. Nor may the time of the video
    /// before, which the page still plays just after someone picked another.
    /// </summary>
    public static int? ResolveLaunchSeconds(YouTubeTarget target, PlayerState? source)
    {
        if (target.IsPlaylistOnly) return null;
        if (source?.VideoId is null || source.VideoId != target.VideoId) return target.StartSeconds;
        // A URL omits second zero. Without a time YouTube can start hours behind live.
        if (source is { IsLive: true, HasPlayed: true, CurrentTime: 0, LiveEdge: > 0 }) return source.LiveEdge;
        return source.CurrentTime ?? target.StartSeconds;
    }

    /// <summary>
    /// Whether the video popped out plays in the Source. One that someone has just picked is about to,
    /// also when the page still shows the video before, paused.
    /// </summary>
    public static bool IsPlaying(YouTubeTarget target, PlayerState? source) =>
        source is not null && (!source.Paused || (!target.IsPlaylistOnly && !source.IsOf(target.VideoId)));

    /// <summary>
    /// A DOM read yields back to the dispatcher, so the YouTube SPA can advance the Source underneath
    /// it (autoplay-next, or a click landing in that instant). Honoring the captured identity blindly
    /// would pop video/playlist A while the Source has already moved to B. For a captured video, an
    /// address with no video id is not positive evidence of a move because hidden-address surfaces are
    /// why Auto carries a captured identity. A playlist-only page always exposes its list in the Source
    /// URL, so it stands only while the live address remains a playlist-only page with the same list.
    ///
    /// So the captured identity stands until the LIVE address positively contradicts it. An address with
    /// no video id is NOT evidence of a move — pages whose URL hides the id are the whole reason the
    /// caller captured an identity instead of re-resolving — so it keeps the captured target rather than
    /// abandoning the launch.
    /// </summary>
    public static bool CapturedTargetStillMatchesSource(YouTubeTarget? captured, string? liveSource)
    {
        if (captured is null) return false;

        if (captured.IsPlaylistOnly)
        {
            if (string.IsNullOrEmpty(captured.PlaylistId)
                || !YouTubeUrlHelper.TryParse(liveSource, out var livePlaylist)
                || !livePlaylist.IsPlaylistOnly)
                return false;

            return string.Equals(captured.PlaylistId, livePlaylist.PlaylistId, StringComparison.Ordinal);
        }

        if (string.IsNullOrEmpty(captured.VideoId)) return false;

        if (!YouTubeUrlHelper.TryParse(liveSource, out var live) || string.IsNullOrEmpty(live.VideoId))
            return true;

        return string.Equals(captured.VideoId, live.VideoId, StringComparison.Ordinal);
    }
}
