using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// Long jumps in a live stream. The video element of a stream's page ends one hour past the place at which the page began, so a page that
/// began further behind cannot get back to the live picture by its element. This measures whether the player gets there, what the page
/// tells meanwhile, and whether that end moves while the page stands still as PiPlay leaves it. Like `live-back` it seeks in a live
/// stream, and every write asks in the same breath: this stream, live, something of it has played, no ad.
/// </summary>
internal static partial class Program
{
    /// <summary>Moves the video to T, looks in the same breath, and then every 100 ms.</summary>
    static string Jump(string to, string act) => $$"""
        const look = () => {
          const g = ask(() => p.getProgressState()) || {}, b = p.querySelector('.ytp-live-badge'), r = v.seekable;
          return { ms: Math.round(performance.now() - from), told: ask(() => p.getCurrentTime()), at: v.currentTime, seeking: v.seeking, ready: v.readyState, played: v.played.length, paused: v.paused, end: r.length ? r.end(r.length - 1) : null,
            behind: g.ingestionTime ? Date.now() / 1000 - g.ingestionTime : null, head: g.seekableEnd ?? null, live: !!b && b.classList.contains('ytp-live-badge-is-livehead'), ad: p.matches('.ad-showing,.ad-interrupting') };
        };
        clearInterval(window.__jumpTimer); const from = performance.now(), before = look(), T = {{to}}; if (!Number.isFinite(T)) throw new Error('no place to go to'); {{act}}
        const log = [look()]; window.__jump = { T, before, log }; window.__jumpTimer = setInterval(() => { if (log.length < 250) log.push(look()); }, 100); return T;
        """;
    const string ByPlayer = "p.seekTo(T, true);", ByElement = "v.currentTime += T - p.getCurrentTime();", Live20 = "before.head - 20", Live3h = "before.head - 10800";

    static async Task SayJump(WebView2 page, string what)
    {
        var raw = JsonSerializer.Deserialize<string>(await Js(page, "JSON.stringify(window.__jump||null)")); if (raw is null or "null") { NotTested(what, "nothing was sent"); return; }
        File.AppendAllText(Path.Combine(s_out, "raw.txt"), $"{what}: {raw}{Environment.NewLine}"); using var all = JsonDocument.Parse(raw); var target = all.RootElement.GetProperty("T").GetDouble(); var x = all.RootElement.GetProperty("log").EnumerateArray().ToArray();
        double N(JsonElement s, string name) => s.GetProperty(name) is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : double.NaN; bool Is(JsonElement s, string name) => s.GetProperty(name).GetBoolean();
        string Look(JsonElement s) => FormattableString.Invariant($"player {N(s, "told") - target:+0.0;-0.0;0.0} s off, element {N(s, "at"):0.0} of {N(s, "end"):0.0}, ready {N(s, "ready")}{(Is(s, "seeking") ? " seeking" : "")}{(Is(s, "paused") ? " paused" : "")}, played {N(s, "played")}{(Is(s, "live") ? ", LIVE lit" : "")}{(Is(s, "ad") ? ", AD" : "")}");
        string Behind(JsonElement s) => double.IsNaN(N(s, "behind")) ? "" : FormattableString.Invariant($", {N(s, "behind"):0.0} s behind live");
        // It plays there when it moves on from look to look, and not from where it was before.
        var before = all.RootElement.GetProperty("before"); var plays = -1;
        for (var i = 1; i < x.Length && plays < 0; i++) if (!Is(x[i], "seeking") && !Is(x[i], "paused") && N(x[i], "ready") > 2 && N(x[i], "at") - N(x[i - 1], "at") is > 0.005 and < 1 && Math.Abs(N(x[i], "at") - N(before, "at") - N(x[i], "ms") / 1000) > 2) plays = i;
        var told = Array.FindIndex(x, s => Math.Abs(N(s, "told") - target) < 1.5); var ad = Array.FindIndex(x, s => Is(s, "ad")); var lost = told < 0 ? -1 : Array.FindIndex(x, told, s => N(s, "told") - target is < -3 || N(s, "told") - target > N(s, "ms") / 1000 + 3);
        Say(FormattableString.Invariant($"     {what}: the player tells the new place {(told < 0 ? "never" : $"after {N(x[told], "ms")} ms")}{(lost < 0 ? "" : $", ANOTHER ONE after {N(x[lost], "ms")} ms")}; {(plays < 0 ? "it does not play there" : $"it plays after {N(x[plays], "ms")} ms, {N(x[plays], "told") - target:0.0} s off")}{(ad < 0 ? "; no ad" : $"; AN AD after {N(x[ad], "ms")} ms")}"));
        Say($"         before  {Look(before)}{Behind(before)}");
        var last = ""; for (var i = 0; i < x.Length; i++) { var now = Look(x[i]); if (i < 4 || i <= Math.Min(plays, 60) || i == plays + 1 || i is 50 or 100 or 150 or 240) { if (now != last) Say($"     {N(x[i], "ms"),6} ms  {now}{Behind(x[i])}"); last = now; } }
    }

    static async Task LiveFarScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        const int far = 39_600; const string history = "https://www.youtube.com/feed/history", silence = "v.muted = true; v.pause(); return v.paused";
        var pages = new List<WebView2>(); for (var i = 0; i < 6; i++) pages.Add(await OwnPage(i)); var still = new List<Task<List<string>>>(); var streams = new List<string>();

        async Task<WebView2?> Plays(WebView2 page, string url, string what) { page.CoreWebView2.Navigate(url); await Task.Delay(700); if (await LivePlays(page, 60_000) is not null) { await Task.Delay(3000); return page; } NotTested(what, $"it did not play: {await LiveNow(page)}"); return null; }
        // As PiPlay leaves the main window's page while the Popout has the video: paused, muted and hidden.
        async Task<bool> Leaves(WebView2 page, string id) { var done = await Send(page, id, "pauses and mutes, as PiPlay does", silence, 5_000, stream: true) is "true"; page.Visibility = Visibility.Hidden; return done; }

        async Task<List<string>> StandsStill(string id, string url, string what)
        {
            var page = await OwnPage(6 + still.Count); var lines = new List<string> { $"{id}, {what}: paused and hidden, and what the page tells every ten seconds" }; if (await Plays(page, url, what) is null || !await Leaves(page, id)) return lines;
            for (var from = Ms; Ms - from < 165_000; await Task.Delay(10_000)) if (await LiveNow(page) is { } s) lines.Add(FormattableString.Invariant($"{(Ms - from) / 1000,4} s  element {s.At:0.0}, its end {s.End:0.0} | player {s.Told:0.0}, its range {s.Start:0.0} to {s.Head:0.0}, loaded {s.Loaded:0.0}, {s.Behind:0.0} s behind live{(s.Paused ? "" : ", NOT PAUSED")}{(s.Ad ? ", AD" : "")}, hidden {await Js(page, "document.hidden")}"));
            return lines;
        }

        foreach (var channel in new[] { "@DWNews/live", "watch?v=4xDzrJKXOOY", "@aljazeeraenglish/live" })
        {
            if (streams.Count == 2) break; if (await StreamAt(browser, channel, RightKind, 40_000) is not { } id || await LiveNow(browser) is not { Head: { } head }) continue;
            streams.Add(id); var url = $"https://www.youtube.com/watch?v={id}"; var old = $"{url}&t={(long)head - far}s"; core.Navigate(history); Case($"{channel}: pages that began 11 hours behind");
            if (streams.Count == 1) { still.Add(StandsStill(id, url, "a page at the live picture")); still.Add(StandsStill(id, old, "a page that began 11 hours behind")); }
            (string What, string To, string Act)[] ways = [("the player, to 20 s behind live", Live20, ByPlayer), ("the player, to 3 h behind live", Live3h, ByPlayer), ("the element, to 20 s behind live", Live20, ByElement), ("the element, to 3 h behind live", Live3h, ByElement)];
            async Task Moves(int i) { if (await Plays(pages[i], old, ways[i].What) is { } page && await Send(page, id, ways[i].What, Jump(ways[i].To, ways[i].Act), 5_000, stream: true) is not null) await Task.Delay(15_500); }
            async Task Paused(int i, bool playsFirst)
            {
                if (await Plays(pages[i], old, "a page that PiPlay has paused") is not { } page || !await Leaves(page, id)) return; await Task.Delay(20_000); page.Visibility = Visibility.Visible;
                if (playsFirst) { await Send(page, id, "plays", "v.muted = false; v.play(); return 'played'", stream: true); await Task.Delay(250); }
                if (await Send(page, id, "the player", Jump(playsFirst ? "before.head" : Live20, ByPlayer), stream: true) is null) return;
                if (!playsFirst) { await Task.Delay(5000); await Send(page, id, "plays", "v.muted = false; v.play(); return 'played'", stream: true); } await Task.Delay(15_500);
            }
            foreach (var page in pages) page.Visibility = Visibility.Visible; await Task.WhenAll(Moves(0), Moves(1), Moves(2), Moves(3), Paused(4, false), Paused(5, true));
            for (var i = 0; i < ways.Length; i++) await SayJump(pages[i], ways[i].What); await SayJump(pages[4], "the player, to 20 s behind live, on a page that stands paused; it is played 5 s later"); await SayJump(pages[5], "the player, to the live picture, 250 ms after a paused page was played again");
            foreach (var page in pages) page.CoreWebView2.Navigate("about:blank");
        }

        // An ordinary video, as soon as it has played, and once more when it has run for a while.
        Case("an ordinary video"); (string What, string Act)[] both = [("the player", ByPlayer), ("the element", "v.currentTime = T;")];
        await Task.WhenAll(both.Select(async (way, i) =>
        {
            pages[i].CoreWebView2.Navigate($"https://www.youtube.com/watch?v={Bunny}"); await Task.Delay(300); if (await Send(pages[i], Bunny, way.What, Jump("200", way.Act), 30_000) is null) return; await Task.Delay(6000);
            await SayJump(pages[i], $"{way.What}, to 200 as soon as it has played"); if (await Send(pages[i], Bunny, way.What, Jump("400", way.Act)) is null) return; await Task.Delay(4000); await SayJump(pages[i], $"{way.What}, to 400 a while later");
        }));
        foreach (var page in pages) page.CoreWebView2.Navigate("about:blank");

        // Auto takes a stream as soon as it is told to play. PiPlay pauses it then, sometimes before anything has loaded. The probe only watches.
        if (streams.Count > 0) for (int i = 1, early = 0; i <= 8 && early < 3 && Ms - s_seen[0].At < 400_000; i++)
        {
            var id = streams[0]; Case($"Auto takes the stream, round {i}"); await SetAuto(false); core.Navigate(history); await Task.Delay(1200); await SetAuto(true); var from = Ms; core.Navigate($"https://www.youtube.com/watch?v={id}");
            if (!await Until(() => Player is { IsLoaded: true }, 20_000)) { NotTested("Auto did not take it", WhyNoPopout()); continue; } await Mute(); await Task.Delay(2500);
            var mine = s_seen.Where(x => x.At >= from && x.Page.StartsWith("Source") && x.State.StartsWith(id)).ToList(); var play = mine.FirstOrDefault(x => x.What == "play"); var pause = mine.FirstOrDefault(x => x.What == "pause"); var s = await LiveNow(browser);
            var ready = pause is null ? "" : System.Text.RegularExpressions.Regex.Match(pause.State, @"ready (\d)").Groups[1].Value; if (ready == "0") early++;
            Say(FormattableString.Invariant($"     {(pause is null || play is null ? "it was not paused" : $"PiPlay paused it {pause.At - play.At} ms after play(), at ready {ready}{(pause.State.Contains(" AD") ? ", in an ad" : "")}")}; it stands at element {s?.At:0.0} of {s?.End:0.0}, {s?.Behind:0} s behind live")); await Closed();
        }
        await SetAuto(false);
        foreach (var page in await Task.WhenAll(still)) { Say("     " + page[0]); foreach (var line in page.Skip(1)) Say("       " + line); }
    }
}
