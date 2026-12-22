namespace PiPlay.Services;

/// <summary>
/// The position and speed of a returned video that its page could not take yet (spec 14): an ad was
/// showing, when nothing may write either (docs/YouTube_Compliance.md), or the video had not loaded.
/// They are set once, as soon as the video itself plays, unless someone has moved on by then.
/// </summary>
internal sealed record LateSeek(string VideoId, int? Seconds, double? PlaybackRate)
{
    /// <summary>One look at the page.</summary>
    /// <param name="retime">Sets time and speed; answers whether the page could take them.</param>
    /// <returns>Whether there is nothing left to do.</returns>
    internal async Task<bool> TryFinishAsync(
        string? address, Func<Task<PlayerState?>> read, Func<int?, double?, Task<bool>> retime)
    {
        if (!YouTubeUrlHelper.TryParse(address, out var page) || page.VideoId != VideoId) return true;
        if (await read() is not { } state || !state.IsOf(VideoId)) return false;

        // After a reload YouTube itself starts the video at the right second.
        var there = state.CurrentTime is { } now && Seconds is { } wanted && Math.Abs(now - wanted) <= 2;
        return await retime(there ? null : Seconds, PlaybackRate);
    }

    /// <summary>What a new Popout should take over: the page itself has not got there yet.</summary>
    internal PlayerState? Correct(PlayerState? state) =>
        state is null || !state.IsOf(VideoId) ? state
        : state with { CurrentTime = Seconds ?? state.CurrentTime, PlaybackRate = PlaybackRate ?? state.PlaybackRate };
}
