using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>
/// The position and speed that a returned video still has to get (spec 14). Its page may not take them yet:
/// an ad is showing, when nothing may write either (docs/YouTube_Compliance.md), YouTube is still starting
/// the video, or its player still holds the one before. So PiPlay looks a few times a second and writes
/// once the page can take them. What someone does in the page meanwhile comes first, and the wait ends
/// after <see cref="Patience"/>.
/// <para>
/// Time and speed go the same way, each on its own. The look after a write tells what came of it: the value
/// is there, the page has the one from before again, which is YouTube's doing, or it has a third one, which
/// is somebody's own.
/// </para>
/// </summary>
/// <param name="pause">The video was paused in the Popout.</param>
internal sealed class LateSeek(string videoId, int? seconds, double? playbackRate, bool pause = false)
{
    internal static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);   // longer than any ad seen
    private const int Tries = 3;
    private const int Near = 2;    // seconds; the page tells whole ones
    private const int Piece = 5;   // seconds; on a stream a jump can land at the start of the piece it falls into

    // What is still owed.
    private int? _seconds = seconds;
    private double? _rate = playbackRate;
    private readonly bool _returnedPaused = pause;
    private bool _pause = pause;

    // What was written and not looked at since. From is null if the page did not say.
    private (double? From, double To, long At)? _sentTime;
    private (double? From, double To)? _sentRate;
    private int _timesTimeFellShort, _timesRateWasTakenBack, _looksWithoutPlace;

    private (int? Place, double? Rate, long At, bool Ad) _last;
    private YouTubeTarget? _page;
    private long? _began;
    private int? _missedTime;
    private double? _missedRate;
    private bool _saidWhy, _gaveUp;

    /// <summary>Marks what this wait put into the page. Another document does not have it.</summary>
    internal string Id { get; init; } = Guid.NewGuid().ToString("N");

    internal bool OpensPage { get; init; }

    internal bool Matches(string? address) =>
        YouTubeUrlHelper.TryParse(address, out var page) && page.VideoId == videoId;

    /// <summary>Restore sound only on the returned video. Keep trying until the page takes it.</summary>
    internal (double? Volume, bool? Muted)? Sound { get; set; }

    /// <summary>Resume the same page once, after restoring sound and trying the position.</summary>
    internal Func<PlayerState, Task<bool>>? Resume { get; set; }

    internal Func<long> Clock { private get; init; } = () => Environment.TickCount64;

    /// <summary>What the video did not get, once PiPlay stops trying.</summary>
    internal (int? Seconds, double? Rate)? Missed =>
        (_missedTime, _missedRate) is (null, null) ? null : (_missedTime, _missedRate);

    /// <summary>One look at the page, and a write if the page can take it.</summary>
    /// <param name="retime">Sets time and speed and pauses, unless the page is no longer the one that was
    /// looked at.</param>
    /// <param name="giveSound">Tells whether the page took it.</param>
    /// <returns>Whether there is nothing left to do.</returns>
    internal async Task<bool> TryFinishAsync(string? address, Func<Task<PlayerState?>> read,
        Func<PlayerState, int?, double?, bool, Task<RetimeResult>> retime, Func<PlayerState, double?, bool?, Task<bool>> giveSound)
    {
        var asked = Clock();
        _began ??= asked;
        if (_gaveUp || !Matches(address)) return true;
        if (asked - _began >= Patience.TotalMilliseconds)
        {
            Log.Warn("Returned video: the page did not take everything in time.");
            (_missedTime, _missedRate) = (_seconds ?? _missedTime, _rate ?? _missedRate);
            return _gaveUp = true;
        }
        // A player that does not name its video may still hold the one before (see PlayerState.Settle).
        if (Follow(await read(), asked) is not { VideoId: not null } state) return false;

        if (Sound is { } sound && await giveSound(state, sound.Volume, sound.Muted)) Sound = null;
        if (IsDone) return true;

        await RetimeAsync(state, retime);
        if (Sound is null && Resume is { } play && await play(state)) Resume = null;
        return IsDone;   // only the next look tells whether time and speed stayed
    }

    private async Task RetimeAsync(PlayerState state, Func<PlayerState, int?, double?, bool, Task<RetimeResult>> retime)
    {
        // A stream that tells no place takes none, and the speed need not wait for it.
        var time = _sentTime is null && state is not { IsLive: true, CurrentTime: null } ? _seconds : null;
        var rate = _sentRate is null && !Same(state.PlaybackRate, _rate) ? _rate : null;
        var pause = _pause && state is { HasPlayed: true, PlaybackRate: not null };   // the video itself plays, no ad
        if (time is null && rate is null && !pause) return;

        var asked = Clock();
        var result = await retime(state, time, rate, pause);
        if (result.Refused is { } why)
        {
            if (!_saidWhy) Log.Info($"Returned video: its position or speed waits ({why}).");
            _saidWhy = true;
            return;
        }
        if (result.Error is { } error) Log.Warn($"Returned video: the page did not take its position or speed ({error}).");
        if (time is { } second && !result.WaitForEdge) _sentTime = (result.From ?? state.CurrentTime, result.Aim ?? second, asked);
        if (rate is { } speed) _sentRate = (result.FromRate ?? state.PlaybackRate, speed);
        if (pause) _pause = false;   // once: who plays it after this wants it to play
    }

    private bool IsDone => _seconds is null && _rate is null && !_pause && Sound is null && Resume is null;

    /// <summary>What a new Popout should take over: the page itself has not got there yet.</summary>
    internal PlayerState? Correct(PlayerState? state) => Follow(state, Clock()) is not { } own ? state
        : own with { CurrentTime = _seconds ?? own.CurrentTime, PlaybackRate = _rate ?? own.PlaybackRate };

    /// <summary>Takes in what a look at the page tells. Every look of this wait has to come through here.</summary>
    /// <param name="asked">When the page was asked. A busy one answers late, and has played on by then.</param>
    /// <returns>The state, or null when it is not one of this video.</returns>
    private PlayerState? Follow(PlayerState? state, long asked)
    {
        if (state is null) return null;   // no answer, so whatever moves meanwhile shows at the next one
        var own = state.VideoId == videoId ? state : null;
        var (before, isFirst) = (_last, _page is null);
        _last = (own?.CurrentTime, own is { IsStarted: true } ? own.PlaybackRate : null, asked, own is { PlaybackRate: null });
        if (own is null) return null;

        // A page that loads anew moves the video too. That is a choice only if its address names another start.
        if (own.NewDocument) (before, _sentTime, _sentRate) = (default, null, null);
        // A live stream goes on further ahead after an ad than it stood.
        if (own.IsLive && before.Ad) before.Place = null;
        var namesAnotherStart = false;
        if (YouTubeUrlHelper.TryParse(own.DocumentUrl, out var page))
        {
            namesAnotherStart = _page is not null && _page.StartSeconds != page.StartSeconds;
            _page = page;
        }

        if (_seconds is { } second) FollowTime(second);
        if (_rate is { } speed) FollowRate(speed);
        // YouTube starts a video before it has a picture. One that stands still with a picture does not start
        // by itself any more, and neither does what has stood still since the pop-out, an ad too. So whoever
        // plays it wants it to play.
        var starts = own is not { IsStarted: true, PlaybackRate: not null } && !(isFirst && !own.NewDocument);
        if (own.PlayPicked || own.Paused && !starts) _pause = false;
        return own;

        void FollowTime(int wanted)
        {
            if (own.TimePicked || namesAnotherStart) { PickedAnotherTime(); return; }
            if (own.CurrentTime is not { } at)
            {
                // A stream that cannot be rewound. If the Popout closed during an ad, nobody could tell. And as
                // an ad ends, the player's word can still be about the ad for a moment.
                if (own is { IsLive: true, IsStarted: true, PlaybackRate: not null } && ++_looksWithoutPlace == 4)
                    (_seconds, _sentTime) = (null, null);
                return;
            }
            _looksWithoutPlace = 0;
            // While paused at both ends even a one-second change was intentional.
            var standing = _returnedPaused && own.Paused;
            var tolerance = standing ? 0 : Near;
            // An ad holds the video where it stands, and playing only moves it on.
            bool IsAt(double place, long since, int near = Near) =>
                at >= place - near && at <= (standing ? Math.Floor(place)
                    : place + (Clock() - since) / 1000.0 * Math.Max(2, own.PlaybackRate ?? 0) + Near);
            bool StillAt(double previous, long since) => standing ? at == Math.Floor(previous) : IsAt(previous, since);

            if (_sentTime is { } sent)
            {
                _sentTime = null;
                // A stream goes only as far as its page knows of, and the page learns more there. That was a step.
                var isStep = own.IsLive && sent.To < wanted - tolerance;
                var backWhereItStood = standing && sent.From is { } old && at == Math.Floor(old) && at != Math.Floor(sent.To);
                var landed = !backWhereItStood && IsAt(sent.To, sent.At, own.IsLive ? Piece : Near);
                if (landed && !isStep) _seconds = null;
                else if (!landed && sent.From is { } from && !StillAt(from, sent.At)) PickedAnotherTime();
                else if (++_timesTimeFellShort == Tries)
                {
                    Log.Warn($"Returned video: its position was not set (the page is at {at} s).");
                    (_missedTime, _seconds) = (wanted, null);
                }
            }
            else if (before.Place is { } last && !StillAt(last, before.At)) PickedAnotherTime();
            else if (OpensPage && wanted == 0 && own.PlayedFromStart)
                _seconds = null;   // the video began there before the first look
            else if (own is { IsStarted: true, PlaybackRate: not null } && Math.Abs(at - wanted) <= tolerance)
                _seconds = null;   // YouTube has started it there itself
        }

        void FollowRate(double wanted)
        {
            if (own.SpeedPicked) { PickedAnotherSpeed(); return; }
            if (own.PlaybackRate is not { } now) return;   // an ad

            if (_sentRate is { } sent)
            {
                _sentRate = null;
                if (Same(now, wanted)) _rate = null;
                else if (sent.From is { } from && !Same(now, from)) PickedAnotherSpeed();
                else if (++_timesRateWasTakenBack == Tries)
                {
                    Log.Warn($"Returned video: its speed was not set (the page went back to {now}).");
                    (_missedRate, _rate) = (wanted, null);
                }
            }
            // YouTube sets a speed of its own as it starts a video, and none after that.
            else if (own.IsStarted && before.Rate is { } last && !Same(now, last)) PickedAnotherSpeed();
            else if (own.IsStarted && Same(now, wanted)) _rate = null;
        }
    }

    private static bool Same(double? a, double? b) => a is { } x && b is { } y && Math.Abs(x - y) < 0.01;

    private void PickedAnotherTime()
    {
        Log.Info("Returned video: another time was picked; the position no longer waits.");
        (_seconds, _sentTime) = (null, null);
    }

    private void PickedAnotherSpeed()
    {
        Log.Info("Returned video: another speed was picked; the one from the Popout is dropped.");
        (_rate, _sentRate) = (null, null);
    }
}
