using System.Diagnostics;
using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>Fail-closed preconditions that must hold before Popout construction can begin.</summary>
internal static class PopoutLaunchPolicy
{
    /// <summary>
    /// A target the popout can launch: a concrete video, or a playlist page whose first playable
    /// item the popout will start (spec 13.1). Anything else keeps the "open a video first"
    /// prompt.
    /// </summary>
    public static bool IsLaunchableTarget(YouTubeTarget? target) => target is { IsValid: true };

    /// <summary>
    /// Whether the acknowledged-suppression contract applies to this launch. A concrete video is
    /// audibly playing on the source, so an unacknowledged suppression must abort (Q-1, fail
    /// closed). A playlist page has no guaranteed video element — there "no video found" is a
    /// legitimate outcome, so suppression is best-effort (a miniplayer, when present, still gets
    /// suppressed by the same script). That holds even after the launch resolves the page's first
    /// playable item onto the target: that video id names what the POPOUT will start, not anything
    /// audible on the source's browse page.
    /// </summary>
    public static bool RequiresAcknowledgedSuppression(YouTubeTarget target) =>
        !string.IsNullOrEmpty(target.VideoId) && !target.IsPlaylistOnly;

    /// <summary>How long the Source's page may take to be silenced.</summary>
    internal static readonly TimeSpan SuppressionPatience = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Transfer playback ownership away from Source or throw into MainWindow's existing rollback
    /// path. Code after this await is unreachable when suppression was not acknowledged. In a page's
    /// first moments one attempt has been seen to fail, so the page is asked again for a moment.
    /// </summary>
    /// <param name="isCurrent">Whether the launch still owns the Source. If not, nothing is asked again.</param>
    /// <returns>How many attempts it took.</returns>
    public static async Task<int> RequireAcknowledgedSourceSuppressionAsync(
        Func<Task<bool>> suppressSourceAsync, Func<bool> isCurrent, TimeSpan? patience = null)
    {
        ArgumentNullException.ThrowIfNull(suppressSourceAsync);
        var clock = Stopwatch.StartNew();
        var attempt = 1;
        for (; !await suppressSourceAsync(); attempt++)
        {
            if (clock.Elapsed >= (patience ?? SuppressionPatience) || !isCurrent())
            {
                throw new InvalidOperationException(
                    $"Source playback suppression was not acknowledged in {attempt} attempt(s); Popout launch was aborted.");
            }
            await Task.Delay(100);
        }
        return attempt;
    }
}
