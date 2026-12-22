using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// Two things that YouTube does with a live stream, and that PiPlay's way back has to live with. It begins some pages by itself at the
/// first second that it still has, hours before the live picture. And a page that stands paused does not hear how far the live picture
/// has gone: it cuts every jump at the one it knows. `live-begin` only watches. `live-far` seeks, as `live-back` does, and every write
/// asks in the same breath: this stream, live, something of it has played, no ad.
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
        const log = [look()]; window.__jump = { T, from, before, log }; window.__jumpTimer = setInterval(() => { if (log.length < 250) log.push(look()); }, 100); return T;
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
        if (all.RootElement.TryGetProperty("again", out var again)) Say($"         (the second act came after {again} ms)"); Say($"         before  {Look(before)}{Behind(before)}");
        for (var i = 0; i < x.Length; i++) if (i <= 16 || i is 25 or 50 or 75 or 100 or 150) Say($"     {N(x[i], "ms"),6} ms  {Look(x[i])}{Behind(x[i])}");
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
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true; const int stands = 160;
        if (await StreamsWithAStart(browser, 1) is not [var id]) return; browser.CoreWebView2.Navigate(YouTubeHistory); Case($"{id}: pages at the live picture are paused and hidden for {stands} s, as PiPlay leaves them, and played again. T is where the live picture is by then");

        // The first act comes 250 ms after the page plays again, the next one 250 ms after that, as PiPlay looks.
        async Task Try(int place, string how, int behind, params string[] acts)
        {
            var page = await OwnPage(place); page.CoreWebView2.Navigate($"https://www.youtube.com/watch?v={id}"); await Task.Delay(1000);
            if (await LivePlays(page, 40_000) is not { } s || s.Head - s.Told > 60) { NotTested(how, $"no page at the live picture: {await LiveNow(page)}"); return; }
            await Task.Delay(3000); var head = (await LiveSoon(page)).Head; var from = Ms; if (await Send(page, id, "pauses and mutes, as PiPlay does", "v.muted = true; v.pause(); return v.paused", 5_000, stream: true) is not "true") { NotTested(how); return; }
            page.Visibility = Visibility.Hidden; await Task.Delay(stands * 1000); page.Visibility = Visibility.Visible; await Send(page, id, "plays", "v.muted = false; v.play(); return 'played'", stream: true);
            for (var i = 0; i < acts.Length; i++)
            {
                await Task.Delay(250); var goal = (head!.Value + (Ms - from) / 1000.0 - behind).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (await Send(page, id, how, i == 0 ? Jump(goal, acts[0]) : $"const j = window.__jump, T = j.T; {acts[i]} j.again = Math.round(performance.now() - j.from); return T;", stream: true) is null) return;
            }
            await Task.Delay(15_500); await SayJump(page, how); page.CoreWebView2.Navigate("about:blank");
        }
        await Task.WhenAll(Try(0, "nothing but play()", 0, ""), Try(1, "player.seekToLiveHead(), then player.seekTo(T), T being a minute behind the live picture", 60, "p.seekToLiveHead();", ByPlayer), Try(2, "player.seekTo(T) twice", 0, ByPlayer, ByPlayer), Try(3, "the element to T twice", 0, ByElement, ByElement));
    }
}
