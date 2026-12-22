using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>
/// The position and speed of a returned video that its page could not take yet (spec 14): an ad was
/// showing, when nothing may write either (docs/YouTube_Compliance.md), or the video had not started.
/// They are set once, as soon as the video itself plays, unless someone has moved on by then.
/// </summary>
internal sealed class LateSeek(string videoId, int? seconds, double? playbackRate)
{
    private const int Near = 2;   // seconds; the page tells whole ones

    private int? _seconds = seconds;
    private (int? Place, long At) _last;
    private YouTubeTarget? _page;

    internal Func<long> Clock { private get; init; } = () => Environment.TickCount64;

    /// <summary>One look at the page.</summary>
    /// <param name="retime">Sets time and speed; answers whether the page could take them.</param>
    /// <returns>Whether there is nothing left to do.</returns>
    internal async Task<bool> TryFinishAsync(
        string? address, Func<Task<PlayerState?>> read, Func<int?, double?, Task<bool>> retime)
    {
        if (!YouTubeUrlHelper.TryParse(address, out var page) || page.VideoId != videoId) return true;
        if (Follow(await read()) is not { } state) return false;

        // After a reload YouTube itself starts the video at the right second.
        var there = state.CurrentTime is { } now && _seconds is { } wanted && Math.Abs(now - wanted) <= Near;
        return await retime(there ? null : _seconds, playbackRate);
    }

    /// <summary>What a new Popout should take over: the page itself has not got there yet.</summary>
    internal PlayerState? Correct(PlayerState? state) => Follow(state) is not { } own ? state
        : own with { CurrentTime = _seconds ?? own.CurrentTime, PlaybackRate = playbackRate ?? own.PlaybackRate };

    /// <summary>
    /// An ad holds the video where it stands, and playing only moves it on. Any other jump is somebody's
    /// own choice, and then the position that waits is out of date. A page that shows no place in between
    /// is loading anew. That moves the video too, but it is a choice only if the address names another start.
    /// </summary>
    /// <returns>The state, or null when it is not one of this video.</returns>
    private PlayerState? Follow(PlayerState? state)
    {
        var own = state is not null && state.IsOf(videoId) ? state : null;
        var look = (Place: own?.CurrentTime, At: Clock());
        if (look.Place - _last.Place is { } moved)
        {
            var playedOn = 2 * (look.At - _last.At) / 1000;   // at twice the speed, should the page answer late
            if (moved < -Near || moved > playedOn + Near) SomeonePicked();
        }
        _last = look;

        if (own is not null && YouTubeUrlHelper.TryParse(own.DocumentUrl, out var page))
        {
            if (_page is not null && _page.StartSeconds != page.StartSeconds) SomeonePicked();
            _page = page;
        }
        return own;
    }

    private void SomeonePicked()
    {
        if (_seconds is null) return;
        Log.Info("Returned video: another time was picked; the position no longer waits.");
        _seconds = null;
    }
}
