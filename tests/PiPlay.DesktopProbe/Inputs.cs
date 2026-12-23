using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// What the probe may do to a player, and the one way in which it does it (docs/YouTube_Compliance.md). On a live page a seek, a
/// pause, Next or a link goes through <see cref="Send"/>: the page asks and acts in the same breath, so nothing can come between.
/// Speeds, keys and presses on YouTube's own controls cannot be asked for in that way, so they are only for the offline page.
/// </summary>
internal static partial class Program
{
    static string Wanted => Environment.GetEnvironmentVariable("PROBE_SCENARIO") ?? "";
    /// <summary>The scenario plays on the probe's own page (OfflinePage.cs), which nothing of YouTube's reaches.</summary>
    static bool Offline => Wanted.StartsWith("offline");

    // The player and its video as PiPlay finds them, for every script of the probe.
    const string Found = "const p=location.pathname.startsWith('/shorts/')&&document.querySelector('#shorts-player')||document.querySelector('#movie_player'),v=p&&p.querySelector('video.html5-main-video'),ask=q=>{try{return q()??null}catch(e){return null}};";

    static int s_notTested;
    /// <summary>Neither passed nor failed: YouTube gave no occasion, or nothing could be sent.</summary>
    static void NotTested(string what, object? detail = null) { s_notTested++; Say($"NOT TESTED  {what}{(detail is null ? "" : $"   [{detail}]")}"); }

    /// <summary>Does something to a player if it has that video, no ad shows, something of it has played and it is no live stream.</summary>
    /// <param name="act">What the page does with its player <c>p</c> and its video <c>v</c>. Its value comes back.</param>
    /// <param name="patience">How long to ask again until it may.</param>
    /// <param name="stream">For a live stream only. How to bring one back is measured in that way (LiveBackScenario.cs).</param>
    /// <returns>Null when nothing was sent. What hangs on it is NOT TESTED then.</returns>
    static async Task<string?> Send(WebView2 page, string? video, string what, string act, int patience = 0, bool stream = false)
    {
        if (video is null || !System.Text.RegularExpressions.Regex.IsMatch(video, "^[A-Za-z0-9_-]{11}$"))
        {
            Say($"     NOT SENT: unknown target   [{what}]");
            return null;
        }
        var script = $$"""
            (() => {
              {{Found}}
              const id = ask(() => p.getVideoData().video_id), live = ask(() => p.getVideoData().isLive), says = ask(() => { const s = p.getPlayerResponse().playabilityStatus; return s.status === 'OK' ? '' : `, and YouTube says ${s.status}: ${s.reason}`; }) || '';
              const expected = {{JsonSerializer.Serialize(video)}}, url = new URL(location.href);
              const named = url.pathname === '/watch' ? url.searchParams.get('v') : url.pathname.startsWith('/shorts/') ? url.pathname.split('/')[2] : null;
              const why = !v || !p.isConnected ? 'there is no player'
                : id !== expected || named !== expected ? `document ${named}, player ${id}, expected ${expected}`
                : live !== {{(stream ? "true" : "false")}} ? `live: ${live}`
                : live && ask(() => p.getProgressState().allowSeeking === true && Number.isFinite(p.getProgressState().seekableEnd)
                    && p.getProgressState().seekableEnd > 0 && Number.isFinite(p.getCurrentTime()) && p.getCurrentTime() >= 0) !== true ? 'no confirmed DVR'
                : v.played.length === 0 || v.readyState < 2 || v.seeking || v.ended || v.error ? `playback is unsettled${says}`
                : document.querySelector('.ad-showing,.ad-interrupting') ? 'an ad shows' : null;
              return why ? { why } : { did: String((() => { {{act}} })()) };
            })()
            """;
        for (var end = Environment.TickCount64 + patience; ; await Task.Delay(20))
        {
            using var answer = JsonDocument.Parse(await Js(page, script)); var x = answer.RootElement;
            if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty("did", out var did)) { Note($"the probe: {what} ({did.GetString()})"); return did.GetString(); }
            if (Environment.TickCount64 < end) continue;
            Say($"     NOT SENT: {(x.ValueKind == JsonValueKind.Object ? x.GetProperty("why").GetString() : "the page did not answer")}   [{what}]"); return null;
        }
    }

    /// <summary>Moves the video. Waits while an ad runs, and for YouTube's own start, which would undo it.</summary>
    static async Task<bool> Seek(WebView2 page, string? video, int seconds) => await Send(page, video, $"seeks to {seconds}", $"v.currentTime = {seconds}", 60_000) is not null;
    static async Task<bool> Pause(WebView2 page, string? video, int patience = 0) => await Send(page, video, "pauses", "v.pause(); return v.paused", patience) is "true";

    /// <summary>Opens a video from a list, on a page that plays none.</summary>
    static async Task<bool> OpenFromList(WebView2 page, string link) => await Js(page, $$"""
        (() => {
          if (!/^\/(?:results$|@|channel\/|user\/|c\/)/.test(location.pathname)) return false;
          if (document.querySelector('.ad-showing,.ad-interrupting') || [...document.querySelectorAll('video')].some(v => !v.paused)) return false;
          const a = [...document.querySelectorAll({{JsonSerializer.Serialize(link)}})].find(a => a.getClientRects().length); if (a) a.click(); return !!a;
        })()
        """) == "true";

    /// <summary>Whether a press or a key would land in a live page.</summary>
    static bool IsYouTubes(IntPtr window, string what)
    {
        if (Offline || !Native.ClassOf(window).StartsWith("Chrome")) return false;
        Say($"     NOT SENT: it would land in YouTube's page   [{what}]"); return true;
    }
}
