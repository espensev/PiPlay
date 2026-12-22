using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// Long jumps in a live stream. YouTube begins some pages of a stream by itself at the first second that it still has. The video element of
/// such a page ends one hour later, so it cannot get to the live picture. (A page whose address names an old time has an element that
/// reaches it.) This measures whether the player gets there, what the page tells meanwhile, and whether that end moves while the page
/// stands still as PiPlay leaves it. Like `live-back` it seeks in a live stream, and every write asks in the same breath: this stream,
/// live, something of it has played, no ad.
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
    const string ByPlayer = "p.seekTo(T, true);", ByElement = "v.currentTime += T - p.getCurrentTime();";

    static async Task SayJump(WebView2 page, string what)
    {
        var raw = JsonSerializer.Deserialize<string>(await Js(page, "JSON.stringify(window.__jump||null)")); if (raw is null or "null") { NotTested(what, "nothing was sent"); return; }
        File.AppendAllText(Path.Combine(s_out, "raw.txt"), $"{what}: {raw}{Environment.NewLine}"); using var all = JsonDocument.Parse(raw); var target = all.RootElement.GetProperty("T").GetDouble(); var x = all.RootElement.GetProperty("log").EnumerateArray().ToArray();
        double N(JsonElement s, string name) => s.GetProperty(name) is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : double.NaN; bool Is(JsonElement s, string name) => s.GetProperty(name).GetBoolean();
        string Look(JsonElement s) => FormattableString.Invariant($"player {N(s, "told") - target:+0.0;-0.0;0.0} s off, element {N(s, "at"):0.0} of {N(s, "end"):0.0}, ready {N(s, "ready")}{(Is(s, "seeking") ? " seeking" : "")}{(Is(s, "paused") ? " paused" : "")}, played {N(s, "played")}{(Is(s, "live") ? ", LIVE lit" : "")}{(Is(s, "ad") ? ", AD" : "")}{(double.IsNaN(N(s, "head")) ? "" : FormattableString.Invariant($", knows the live picture at {N(s, "head") - target:+0;-0;0}"))}");
        string Behind(JsonElement s) => double.IsNaN(N(s, "behind")) ? "" : FormattableString.Invariant($", {N(s, "behind"):0.0} s behind live");
        // It plays there when it moves on from look to look, and not from where it was before.
        var before = all.RootElement.GetProperty("before"); var plays = -1;
        for (var i = 1; i < x.Length && plays < 0; i++) if (!Is(x[i], "seeking") && !Is(x[i], "paused") && N(x[i], "ready") > 2 && N(x[i], "at") - N(x[i - 1], "at") is > 0.005 and < 1 && Math.Abs(N(x[i], "at") - N(before, "at") - N(x[i], "ms") / 1000) > 2) plays = i;
        var told = Array.FindIndex(x, s => Math.Abs(N(s, "told") - target) < 1.5); var ad = Array.FindIndex(x, s => Is(s, "ad")); var lost = told < 0 ? -1 : Array.FindIndex(x, told, s => N(s, "told") - target is < -3 || N(s, "told") - target > N(s, "ms") / 1000 + 3);
        Say(FormattableString.Invariant($"     {what}: the player tells the new place {(told < 0 ? "never" : $"after {N(x[told], "ms")} ms")}{(lost < 0 ? "" : $", ANOTHER ONE after {N(x[lost], "ms")} ms")}; {(plays < 0 ? "it does not play there" : $"it plays after {N(x[plays], "ms")} ms, {N(x[plays], "told") - target:0.0} s off")}{(ad < 0 ? "; no ad" : $"; AN AD after {N(x[ad], "ms")} ms")}"));
        Say($"         before  {Look(before)}{Behind(before)}");
        var last = ""; for (var i = 0; i < x.Length; i++) { var now = Look(x[i]); if (i < 4 || i <= Math.Min(plays, 60) || i == plays + 1 || i is 50 or 100 or 150 or 240) { if (now != last) Say($"     {N(x[i], "ms"),6} ms  {now}{Behind(x[i])}"); last = now; } }
    }

    /// <summary>Opens the plain address of a stream and reads the page once, five seconds later, by one script. Where has YouTube begun it?</summary>
    static async Task<string> Begins(WebView2 page, string id, string? before)
    {
        if (before is not null) { page.CoreWebView2.Navigate(before); await Task.Delay(1500); } page.CoreWebView2.Navigate($"https://www.youtube.com/watch?v={id}"); await Task.Delay(5000);
        using var all = JsonDocument.Parse(JsonSerializer.Deserialize<string>(await Js(page, $"JSON.stringify([{LiveLook}, document.hidden, innerWidth, innerHeight, document.referrer, history.length])"))!); var x = all.RootElement;
        if (x[0].GetString() is not { } raw) return "there is no player"; var s = new Stream(JsonDocument.Parse(raw).RootElement.Clone()); File.AppendAllText(Path.Combine(s_out, "raw.txt"), $"begins: {raw}{Environment.NewLine}");
        return FormattableString.Invariant($"{(s.Ad ? "an ad shows, so nobody can tell" : s.Behind > 600 ? "AT THE START" : "at the live picture")}   [{s.Behind:0} s behind live, element {s.At:0.0} of {s.End:0.0}; hidden {x[1]}, {x[2]} x {x[3]}, {(before is null ? "a new browser" : "after another page of YouTube's")}, referrer \"{x[4].GetString()}\", {x[5]} in its history]");
    }

    const string YouTubeHistory = "https://www.youtube.com/feed/history";
    /// <summary>Streams in which viewers may go back, and which are old enough to tell their start from the live picture.</summary>
    static async Task<List<string>> StreamsWithAStart(WebView2 browser, int most)
    {
        var found = new List<string>(); foreach (var channel in new[] { "@DWNews/live", "@SkyNews/live", "@aljazeeraenglish/live" }) if (found.Count < most && await StreamAt(browser, channel, s => s.Ad || s is { MaySeek: true, Told: > 4500 }, 40_000) is { } id) found.Add(id);
        if (found.Count == 0) NotTested("a live stream in which viewers may go back: none was found"); return found;
    }

    static async Task LiveBeginScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        if (await StreamsWithAStart(browser, 1) is not [var first]) return;

        // Where does YouTube begin a stream at its plain address: at the live picture, or at the first second that it still has? In the main window with and without the
        // recorder, in bare browsers of the same environment, and in the main window with Auto on, where PiPlay stops the video at once. The probe only watches.
        Case("where a stream begins at its plain address"); var large = new Size(browser.ActualWidth, browser.ActualHeight); var used = await OwnPage(size: large);
        string Marks(long from)
        {
            var mine = s_seen.Where(x => x.At >= from && x.Page.StartsWith("Source") && x.State.StartsWith(first)).OrderBy(x => x.At).ToList(); var play = mine.FirstOrDefault(x => x.What == "play"); var pause = mine.FirstOrDefault(x => x.What == "pause");
            string In(Seen? x, string pattern) => System.Text.RegularExpressions.Regex.Match(x?.State ?? "", pattern).Groups[1].Value;
            return $"at its first play() the player told {In(play, @"told=(\S+)")}{(pause is null || play is null ? "" : $", paused {pause.At - play.At} ms later at ready {In(pause, @"ready (\d)")}")}";
        }
        for (var i = 1; i <= 3; i++)
        {
            var from = Ms; Say($"     {i} a, the main window with the recorder:     {await Begins(browser, first, YouTubeHistory)}; {Marks(from)}");
            core.RemoveScriptToExecuteOnDocumentCreated(s_recorders["Source"]); Say($"     {i} b, the main window without the recorder:  {await Begins(browser, first, YouTubeHistory)}"); await Listen(core, "Source");
            Say($"     {i} c, a bare browser as large as that one:   {await Begins(used, first, YouTubeHistory)}");
            foreach (var (name, size) in new[] { ("d, a new bare browser, as large:            ", large), ("e, a new bare browser, as small as a Popout: ", new Size(640, 360)) }) { var bare = await OwnPage(size: size); Say($"     {i} {name} {await Begins(bare, first, null)}"); Window.GetWindow(bare)!.Close(); bare.Dispose(); }
        }
        Window.GetWindow(used)!.Close(); used.Dispose();   // it lies over the main window's buttons
        for (var i = 1; i <= 3; i++)
        {
            await SetAuto(false); core.Navigate(YouTubeHistory); await Task.Delay(1500); await SetAuto(true); var from = Ms; core.Navigate($"https://www.youtube.com/watch?v={first}"); await Until(() => Player is { IsLoaded: true }, 20_000); await Mute(); await Task.Delay(2500); var s = await LiveNow(browser);
            Say(FormattableString.Invariant($"     {i} f, the main window with Auto on:           {(s is null or { Ad: true } ? "nobody can tell" : s.Behind > 600 ? "AT THE START" : "at the live picture")}   [{s?.Behind:0} s behind live, element {s?.At:0.0} of {s?.End:0.0}]; {Marks(from)}")); await Closed();
        }
        await SetAuto(false);
    }

    static async Task LiveFarScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        if (await StreamsWithAStart(browser, 1) is not [var id]) return; browser.CoreWebView2.Navigate(YouTubeHistory); Case($"{id}: to the live picture of now, from pages that have stood still as PiPlay leaves them");

        // Every page plays, is paused, muted and hidden, stands for a while, is shown and played again, and jumps 250 ms later to where the live picture is by now. A page that stands still does not hear of that.
        async Task Try(int place, bool atTheStart, int seconds, string by, string act)
        {
            var page = await OwnPage(place); var what = $"a page {(atTheStart ? "that YouTube began at the start" : "at the live picture")}, paused for {seconds} s: {by}, to the live picture of now"; var found = false;
            // YouTube does that by itself, only in a browser that has already shown something, and not every time.
            for (var i = 0; i < (atTheStart ? 6 : 1) && !found; i++)
            {
                if (atTheStart) { page.CoreWebView2.Navigate(YouTubeHistory); await Task.Delay(1500); } page.CoreWebView2.Navigate($"https://www.youtube.com/watch?v={id}"); await Task.Delay(1000);
                found = await LivePlays(page, 40_000) is { } s && (s.Head - s.Told > s.End - s.At) == atTheStart; await Task.Delay(2000);
            }
            if (!found) { NotTested(what, $"no page of this kind came: {await LiveNow(page)}"); return; }
            var head = (await LiveSoon(page)).Head; var from = Ms; if (await Send(page, id, "pauses and mutes, as PiPlay does", "v.muted = true; v.pause(); return v.paused", 5_000, stream: true) is not "true") { NotTested(what); return; }
            page.Visibility = Visibility.Hidden; var lines = new List<string>(); for (var end = from + seconds * 1000; Ms < end; await Task.Delay(Math.Min(20_000, (int)Math.Max(1, end - Ms))))
                if (await LiveNow(page) is { } s) lines.Add(FormattableString.Invariant($"{(Ms - from) / 1000,4} s  element {s.At:0.0}, its end {s.End:0.0} | player {s.Told:0.0}, its range {s.Start:0.0} to {s.Head:0.0}, {s.Behind:0.0} s behind live{(s.Paused ? "" : ", NOT PAUSED")}"));
            page.Visibility = Visibility.Visible; await Send(page, id, "plays", "v.muted = false; v.play(); return 'played'", stream: true); await Task.Delay(250);
            if (await Send(page, id, by, Jump((head!.Value + (Ms - from) / 1000.0).ToString(System.Globalization.CultureInfo.InvariantCulture), act), stream: true) is not null) await Task.Delay(15_500);
            Say($"     {what}. Meanwhile it told:"); foreach (var line in lines) Say("       " + line); await SayJump(page, what); page.CoreWebView2.Navigate("about:blank");
        }
        await Task.WhenAll(Try(0, true, 20, "the player", ByPlayer), Try(1, false, 160, "the player", ByPlayer), Try(2, false, 160, "the element", ByElement));
    }
}
