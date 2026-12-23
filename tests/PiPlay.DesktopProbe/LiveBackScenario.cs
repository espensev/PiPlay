using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// Ways to bring a stream back, side by side: each in a page of its own that has been open for two minutes and was then paused and
/// muted for 20 seconds, as PiPlay does while a Popout has the video. The writes are the subject here, so this one scenario seeks in a
/// live stream. Every write asks in the same breath: this stream, live, something of it has played, no ad.
/// </summary>
internal static partial class Program
{
    // Every 100 ms from the return on: [ms, element, ready, paused, seeking, player's time, behind live, at the head, rate, ad]
    const string AfterReturn = """
        ;clearInterval(window.__afterTimer); const from = Date.now(), log = window.__after = [];
        window.__afterTimer = setInterval(() => {
          const g = ask(() => p.getProgressState()) || {};
          log.push([Date.now() - from, v.currentTime, v.readyState, v.paused, v.seeking, ask(() => p.getCurrentTime()), g.ingestionTime ? Date.now() / 1000 - g.ingestionTime : null, !!g.isAtLiveHead, v.playbackRate, p.matches('.ad-showing,.ad-interrupting')]);
        }, 100);
        """;

    /// <param name="told">The Popout's place on the stream's own clock as it closed, and when that was.</param>
    static async Task SayWayBack(WebView2 page, string way, double told, double wall, int[] at)
    {
        var raw = JsonSerializer.Deserialize<string>(await Js(page, "JSON.stringify([window.__after||[],(window.__after||[]).length?Date.now()-window.__after.at(-1)[0]:0])")); using var all = JsonDocument.Parse(raw!);
        var x = all.RootElement[0].EnumerateArray().ToArray(); if (x.Length < 5) { NotTested(way, "no samples"); return; }
        double N(JsonElement s, int i) => s[i].ValueKind == JsonValueKind.Number ? s[i].GetDouble() : double.NaN;
        var began = all.RootElement[1].GetInt64() / 1000.0; string line = "", still = ""; double? since = null;
        for (var i = 1; i < x.Length; i++)
        {
            var moves = N(x[i], 1) - N(x[i - 1], 1) > 0.005;
            if (!moves) since ??= N(x[i - 1], 0);
            if (since is { } s && (moves || i == x.Length - 1)) { if (N(x[i], 0) - s > 350) still += FormattableString.Invariant($" {s / 1000:0.0}-{N(x[i], 0) / 1000:0.0} s{(moves ? "" : " (to the end)")} (ready {x[i - 1][2]}, paused {x[i - 1][3]}, seeking {x[i - 1][4]})"); since = null; }
        }
        foreach (var second in at)
        {
            var s = x.FirstOrDefault(s => N(s, 0) >= second * 1000); if (s.ValueKind == JsonValueKind.Undefined) continue;
            line += FormattableString.Invariant($" {second} s: {N(s, 6):0.0} behind{(s[7].GetBoolean() ? " at head" : "")}{(s[9].GetBoolean() ? " AD" : "")}, ready {s[2]}{(s[3].GetBoolean() ? " paused" : "")}, element {N(s, 1):0.0}, off the Popout's moment by {N(s, 5) - (told + began + N(s, 0) / 1000 - wall):0.0};");
        }
        var rates = string.Join("/", x.Select(s => N(s, 8)).Distinct().Select(r => r.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Say($"     {way,-46}{line}  stands still:{(still == "" ? " never" : still)}; rate {rates}");
    }

    static async Task LiveBackScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        var locked = Wanted.EndsWith("-locked"); if (await FindStream(browser, RightKind) is not { } id) { NotTested("a live stream of this kind: none was found"); return; }
        browser.CoreWebView2.Navigate("https://www.youtube.com/feed/history"); var url = $"https://www.youtube.com/watch?v={id}";

        (string Way, string Act, bool Pauses)[] ways =
        [
            ("A  no time, just play", "", true), ("B  element += Popout's time - own time", "v.currentTime += T - p.getCurrentTime();", true),
            ("C  player.seekTo(Popout's time, true)", "p.seekTo(T, true);", true), ("D  player.seekToLiveHead()", "p.seekToLiveHead();", true),
            ("today: the Popout's element time", "v.currentTime = E;", true), ("the same write, never paused", "v.currentTime = E;", false),
        ];
        var pages = new List<WebView2>(); for (var i = 0; i < ways.Length; i++) pages.Add(await OwnPage(i)); var popout = await OwnPage(ways.Length);
        foreach (var page in pages) page.CoreWebView2.Navigate(url); var opened = Ms;
        await Task.WhenAll(pages.Select(page => LivePlays(page, 90_000))); await SayLive("the first page", pages[0]);

        // F. What a time in the address does, for a main window at the head and for one that is ten minutes behind.
        foreach (var (what, time) in new (string, Func<Stream, double?>)[] { ("the element's time", s => s.At), ("the element's time ten minutes ago", s => s.At - 600), ("the player's time", s => s.Told), ("the player's time ten minutes ago", s => s.Told - 600) })
        {
            if (await LiveNow(pages[0]) is not { } source || !source.DvrSource(id) || time(source) is not (>= 0 and { } stamp))
            { NotTested(what, "unconfirmed DVR timestamp"); continue; }
            var t = (long)stamp; popout.CoreWebView2.Navigate("about:blank"); await Task.Delay(300); popout.CoreWebView2.Navigate($"{url}&t={t}s");
            if (await LivePlays(popout, 45_000) is null) NotTested($"&t={t}s, {what}", await LiveNow(popout)); else { await Task.Delay(1500); await SayLive($"&t={t}s, {what}", popout); }
        }

        async Task<bool> Out(IEnumerable<int> which, Func<Task<bool>> popsOut, int ms)
        {
            var silent = which.Where(i => ways[i].Pauses).ToList(); const string silence = "if (!v.muted || !v.paused) { v.muted = true; v.pause(); } return v.paused";
            async Task<bool> PausePages()
            {
                foreach (var i in silent)
                    if (await Send(pages[i], id, "pauses and mutes, as PiPlay does", silence, stream: true) != "true") return false;
                return true;
            }
            if (!await PausePages() || !await popsOut()) return false;
            for (var end = Ms + ms; Ms < end; await Task.Delay(1000)) if (!await PausePages()) return false;
            return true;
        }
        async Task Back(IEnumerable<int> which, string title, int[] at)
        {
            var there = await SayLive("the Popout as it closes", popout);
            if (there is null || !there.DvrSource(id)) { NotTested(title, "unconfirmed Popout clock"); return; }
            var sent = new List<int>();
            var wall = there.X.GetProperty("wall").GetDouble(); Say("  == " + title);
            foreach (var i in which) if (await Send(pages[i], id, ways[i].Way, FormattableString.Invariant($"const T = {there.Told}, E = {Math.Floor(there.At!.Value)}; v.muted = false; {ways[i].Act} v.play(); {AfterReturn} return 'sent'"), stream: true) is "sent") sent.Add(i); else NotTested(ways[i].Way);
            popout.CoreWebView2.Navigate("about:blank"); await Task.Delay(at[^1] * 1000 + 500);
            foreach (var i in sent) await SayWayBack(pages[i], ways[i].Way, there.Told!.Value, wall, at);
        }

        await Until(() => Ms - opened > 120_000, 120_000); popout.CoreWebView2.Navigate("about:blank");
        for (var i = 0; i < ways.Length; i++) await SayLive($"page {i + 1} before the pop-out", pages[i]);
        if (await LiveNow(pages[0]) is not { Told: { } start } first || !first.DvrSource(id)) { NotTested("unconfirmed DVR source"); return; }
        var all = Enumerable.Range(0, ways.Length).ToArray(); var from = (long)start;   // the element's time would open an old stream 12 hours back
        if (!await Out(all, async () => { popout.CoreWebView2.Navigate($"{url}&t={from}s"); await Task.Delay(200); return true; }, 20_000)) { NotTested("could not prepare the return"); return; }
        await SayLive("page 1, still paused", pages[0]);
        await Back(all, "back after 20 s, the Popout at the head", [1, 3, 8, 15, 30]);

        // E. A Popout that somebody has put ten minutes behind.
        if (locked) return;
        if (!await Out([1, 2], async () =>
        {
            popout.CoreWebView2.Navigate(url); await Task.Delay(500); await LivePlays(popout, 45_000); await Task.Delay(1000);
            return await Send(popout, id, "goes back ten minutes", "p.seekTo(p.getCurrentTime() - 600, true); return 'sent'", 30_000, stream: true) is "sent";
        }, 15_000)) { NotTested("a Popout ten minutes behind"); return; }
        await Back([1, 2], "back from a Popout ten minutes behind", [1, 3, 8, 15]);
    }
}
