using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>
/// The position and speed that a returned video still has to get (spec 14). Its page may not take them yet:
/// an ad is showing, when nothing may write either (docs/YouTube_Compliance.md), YouTube is still starting
/// the video, or its player still holds the one before. So PiPlay looks a few times a second and writes
/// once the page can take them. What someone does in the page meanwhile comes first, and the wait ends
/// after <see cref="Patience"/>.
/// </summary>
internal sealed class LateSeek(string videoId, int? seconds, double? playbackRate)
{
    internal static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);   // longer than any ad seen
    private const int Tries = 3;
    private const int Near = 2;   // seconds; the page tells whole ones

    private int? _seconds = seconds;
    private double? _rate = playbackRate;
    private (int? Place, long At) _last;
    private YouTubeTarget? _page;
    private long? _began;
    private (double Place, long At)? _written;
    private int _failures;
    private bool _saidWhy;

    /// <summary>Marks what this wait put into the page. Another document does not have it.</summary>
    internal string Id { get; } = Guid.NewGuid().ToString("N");

    internal Func<long> Clock { private get; init; } = () => Environment.TickCount64;

    /// <summary>What the video did not get, once PiPlay stops trying.</summary>
    internal (int? Seconds, double? Rate)? Missed { get; private set; }

    /// <summary>One look at the page, and a write if the page can take it.</summary>
    /// <param name="retime">Sets time and speed, unless the page is no longer the one that was looked at.</param>
    /// <returns>Whether there is nothing left to do.</returns>
    internal async Task<bool> TryFinishAsync(string? address, Func<Task<PlayerState?>> read,
        Func<PlayerState, int?, double?, Task<RetimeResult>> retime)
    {
        _began ??= Clock();
        if (!YouTubeUrlHelper.TryParse(address, out var page) || page.VideoId != videoId) return true;
        if (Clock() - _began >= Patience.TotalMilliseconds) return GiveUp("the page could not take it in time", _seconds, _rate);
        if (Follow(await read()) is not { } state) return false;
        if (state.NewDocument) _written = null;
        if (_written is { } written && Settled(state, written) is { } done) return done;

        // After a reload YouTube itself starts the video at the right second.
        var there = state.CurrentTime is { } now && _seconds is { } wanted && Math.Abs(now - wanted) <= Near;
        var (time, rate) = (there ? null : _seconds, state.PlaybackRate == _rate ? null : _rate);
        if (time is null && rate is null && (state.PlaybackRate is not null || _rate is null)) return true;

        var result = await retime(state, time, rate);
        if (result.Refused is { } why)
        {
            if (!_saidWhy) Log.Info($"Returned video: its position waits ({why}).");
            _saidWhy = true;
            return false;
        }
        if (!result.Holds) return Failed(result.Error ?? "the page did not keep it", time, rate);
        if (time is null) return true;
        _written = (result.Aim ?? time.Value, Clock());
        return false;   // the next look tells whether it stayed
    }

    /// <summary>YouTube can still take back a place that it accepted.</summary>
    /// <returns>The answer to <see cref="TryFinishAsync"/>, or null to write again.</returns>
    private bool? Settled(PlayerState state, (double Place, long At) written)
    {
        if (_seconds is null) return true;           // someone has moved on since
        if (state.CurrentTime is not { } now) return false;
        if (now >= written.Place - Near && now <= written.Place + PlayedSince(written.At) + Near) return true;
        _written = null;
        return Failed($"the page went back to {now} s", _seconds, null) ? true : null;
    }

    private bool Failed(string why, int? time, double? rate) => ++_failures >= Tries && GiveUp(why, time, rate);

    private bool GiveUp(string why, int? time, double? rate)
    {
        Log.Warn($"Returned video: its position or speed was not set ({why}).");
        Missed = (time, rate);
        return true;
    }

    /// <summary>What a new Popout should take over: the page itself has not got there yet.</summary>
    internal PlayerState? Correct(PlayerState? state) => Follow(state) is not { } own ? state
        : own with { CurrentTime = _seconds ?? own.CurrentTime, PlaybackRate = _rate ?? own.PlaybackRate };

    /// <summary>
    /// An ad holds the video where it stands, and playing only moves it on. Any other jump is somebody's
    /// own choice, and then the position that waits is out of date. The page also tells of a press on
    /// YouTube's own controls. A page that loads anew moves the video too, but that is a choice only if
    /// its address names another start.
    /// </summary>
    /// <returns>The state, or null when it is not one of this video.</returns>
    private PlayerState? Follow(PlayerState? state)
    {
        var own = state is not null && state.IsOf(videoId) ? state : null;
        if (own is { TimePicked: true }) SomeonePicked();
        if (own is { SpeedPicked: true } && _rate is not null)
        {
            Log.Info("Returned video: another speed was picked; the one from the Popout is dropped.");
            _rate = null;
        }

        var look = (Place: own?.CurrentTime, At: Clock());
        if (_written is null && own is { NewDocument: false } && look.Place - _last.Place is { } moved
            && (moved < -Near || moved > PlayedSince(_last.At) + Near)) SomeonePicked();
        _last = look;

        if (own is not null && YouTubeUrlHelper.TryParse(own.DocumentUrl, out var page))
        {
            if (_page is not null && _page.StartSeconds != page.StartSeconds) SomeonePicked();
            _page = page;
        }
        return own;
    }

    private long PlayedSince(long at) => 2 * (Clock() - at) / 1000;   // at twice the speed, should the page answer late

    private void SomeonePicked()
    {
        if (_seconds is null) return;
        Log.Info("Returned video: another time was picked; the position no longer waits.");
        _seconds = null;
    }
}
