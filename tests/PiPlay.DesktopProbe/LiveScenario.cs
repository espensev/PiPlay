using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Services;

/// <summary>How far a stream plays behind the live picture: in the main window, in the Popout and after the return. The probe only watches, pops out and brings back.</summary>
internal static partial class Program
{
    // Three clocks: the element's (each page begins its own), the player's (the stream's own), and the wall clock at which YouTube took in what shows now.
    const string LiveLook = """
        (() => {
          const p = document.querySelector('#movie_player'), v = p && p.querySelector('video.html5-main-video'); if (!v) return null;
          const ask = q => { try { return q() ?? null; } catch (e) { return null; } }, end = r => r.length ? r.end(r.length - 1) : null, badge = p.querySelector('.ytp-live-badge');
          return JSON.stringify({
            id: ask(() => p.getVideoData().video_id), live: !!ask(() => p.getVideoData().isLive), ad: p.classList.contains('ad-showing') || p.classList.contains('ad-interrupting'),
            ready: v.readyState, paused: v.paused, seeking: v.seeking, played: v.played.length, rate: v.playbackRate, wall: Date.now() / 1000,
            at: v.currentTime, duration: Number.isFinite(v.duration) ? v.duration : null, from: v.seekable.length ? v.seekable.start(0) : null, to: end(v.seekable), buffered: end(v.buffered),
            told: ask(() => p.getCurrentTime()), toldDuration: ask(() => p.getDuration()), progress: ask(() => p.getProgressState()),
            badge: badge && [badge.className, badge.disabled ? 'disabled' : 'enabled', badge.getAttribute('aria-label'), getComputedStyle(badge).display].join(' | '),
            names: Object.keys(p).filter(k => typeof p[k] === 'function' && /live|head|seek|latency|wall/i.test(k)).join(' '),
            stats: Object.fromEntries(Object.entries(ask(() => p.getStatsForNerds()) || {}).filter(([k]) => /live|latency|buffer/i.test(k))) });
        })()
        """;

    sealed record Stream(JsonElement X)
    {
        double? N(string name) => X.GetProperty(name) is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : null;
        double? P(string name) => X.GetProperty("progress") is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetDouble() : null;
        public string? Id => X.GetProperty("id").GetString();
        public bool Live => X.GetProperty("live").GetBoolean();
        public bool Ad => X.GetProperty("ad").GetBoolean();
        public bool Paused => X.GetProperty("paused").GetBoolean();
        public bool Plays => !Ad && !Paused && !X.GetProperty("seeking").GetBoolean() && N("ready") > 2 && N("played") > 0;
        public double? At => N("at");
        public double? Told => N("told");
        /// <summary>Seconds between now and the moment at which YouTube took in what shows.</summary>
        public double? Behind => P("ingestionTime") is > 1e9 and { } taken ? N("wall") - taken : null;
        public bool? MaySeek => Flag("allowSeeking");
        public bool? AtHead => Flag("isAtLiveHead");
        public double? Offset => P("offset");
        bool? Flag(string name) => X.GetProperty("progress") is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var h) && h.ValueKind is JsonValueKind.True or JsonValueKind.False ? h.GetBoolean() : null;
        public override string ToString() => FormattableString.Invariant(
            $"element {At:0.0} of {N("duration"):0.0}, seekable {N("from"):0.0}-{N("to"):0.0}, buffered to {N("buffered"):0.0} | player {Told:0.0} of {N("toldDuration"):0.0}, seekable {P("seekableStart"):0.0}-{P("seekableEnd"):0.0}, at head {AtHead}, may seek {MaySeek}, offset {Offset:0.0} | behind live: wall clock {Behind:0.0}, player {P("seekableEnd") - P("current"):0.0}, duration-time {N("toldDuration") - Told:0.0} | {(Live ? "isLive" : "not live")}{(Ad ? ", AD" : "")}{(Paused ? ", paused" : "")}, ready {N("ready")}, rate {N("rate")} | badge {X.GetProperty("badge")}");
    }

    static async Task<Stream?> LiveNow(WebView2 v) => JsonSerializer.Deserialize<string>(await Js(v, LiveLook)) is { } raw ? new Stream(JsonDocument.Parse(raw).RootElement.Clone()) : null;
    static async Task<Stream?> SayLive(string when, WebView2 v) { var s = await LiveNow(v); Say($"     {when,-34} {s?.ToString() ?? "no video"}"); File.AppendAllText(Path.Combine(s_out, "raw.txt"), $"{when}: {s?.X}{Environment.NewLine}"); return s; }
    static async Task<Stream?> LivePlays(WebView2 v, int ms) { for (var end = Environment.TickCount64 + ms; Environment.TickCount64 < end; await Task.Delay(100)) if (await LiveNow(v) is { Plays: true } s) return s; return null; }

    /// <summary>A page beside the app's own two, in a window of its own on this same hidden desktop.</summary>
    static async Task<WebView2> OwnPage()
    {
        var v = new WebView2(); new Window { Title = "own page", Left = 1000, Top = 500, Width = 900, Height = 560, ShowActivated = false, Content = v }.Show();
        await v.EnsureCoreWebView2Async(App.SharedWebViewEnvironment.Environment); v.CoreWebView2.IsMuted = true; return v;
    }

    static long s_appLogAt;
    /// <summary>What PiPlay itself wrote to its log since the last call.</summary>
    static void SayAppLog(string about = "Popout|opout |Returned|Auto|Source took")
    {
        var lines = ReadShared(AppPaths.LogFile).ToArray();
        foreach (var l in lines.Skip((int)s_appLogAt).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, about))) Say("     PiPlay's log: " + l);
        s_appLogAt = lines.Length;
    }

    /// <summary>The first stream that runs now and plays without an ad.</summary>
    /// <param name="maySeek">Whether YouTube lets its viewers go back in it.</param>
    static async Task<string?> FindStream(WebView2 v, bool maySeek)
    {
        foreach (var page in new[] { "@aljazeeraenglish/live", "@SkyNews/live", "@DWNews/live", "watch?v=DPBh1fYecnc", "@NASA/live", "@LofiGirl/live", "watch?v=2zKW4oyYVZM", "watch?v=jfKfPfyJRdk", "watch?v=4xDzrJKXOOY" })
        {
            v.CoreWebView2.Navigate("https://www.youtube.com/" + page); await Task.Delay(1500); var s = await LivePlays(v, 30_000);
            Say($"     {page}: {(s is null ? "does not play" : s.Live ? $"runs now, {s.Id}, viewers may seek: {s.MaySeek}" : "is no live stream")}"); if (s is { Live: true, Id: { } id } && s.MaySeek == maySeek) return id;
        }
        return null;
    }

    static async Task LiveScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton"); var auto = Named<ToggleButton>("AutoToggle");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        if (await FindStream(browser, maySeek: Environment.GetEnvironmentVariable("PROBE_STREAM") != "locked") is not { } id) { Say("NOT TESTED  a live stream: none runs"); return; }
        var opened = Ms; var first = (await SayLive("the main window", browser))!; Say("     raw: " + first.X);

        // 1. Meanwhile, in a page of its own: what YouTube makes of a time in the address of a stream.
        var own = await OwnPage(); var url = $"https://www.youtube.com/watch?v={id}";
        foreach (var what in new[] { "the element's time", "the player's time", "the player's time ten minutes ago", "no time" })
        {
            var now = await LiveNow(browser); var t = what.StartsWith("no") ? "" : FormattableString.Invariant($"&t={(what.Contains("element") ? now!.At : what.Contains("ago") ? now!.Told - 600 : now!.Told):0}s");
            own.CoreWebView2.Navigate("about:blank"); await Task.Delay(300); own.CoreWebView2.Navigate(url + t); Say($"  == a page opened with {what}: {url + t}");
            if (await LivePlays(own, 60_000) is null) { Say($"NOT TESTED  {what}: it did not play   [{await LiveNow(own)}]"); continue; }
            await SayLive("as it begins to play", own); await Task.Delay(5000); await SayLive("5 s later", own); await SayLive("the main window at that time", browser);
        }

        // 2. The way out and back.
        async Task There(string how, bool byAuto)
        {
            Say($"  == {how}"); SayAppLog("^$"); Stream? before = null;
            if (byAuto) while (Player is null && Ms - opened < 60_000) { before = await LiveNow(browser) ?? before; await Task.Delay(30); }
            else { before = await LiveNow(browser); await Click(popOut); }
            if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check($"the Popout opens: {how}", false, Dialog()?.Title); Dialog()?.Close(); return; }
            Say($"     {"the main window before the pop-out",-34} {before}"); await Mute(); var p = Player!; var page = PageOf(p); Say("     the Popout opens " + p.CurrentLiveUrl);
            if (await LivePlays(page, 60_000) is null) Say($"NOT TESTED  {how}: the Popout did not play   [{await LiveNow(page)}]");
            await SayLive("the Popout as it begins to play", page); await Task.Delay(8000); await SayLive("the Popout 8 s later", page); await SayLive("the main window, still paused", browser);
            await SayLive("the Popout as it closes", page); Say($"     PiPlay holds {p.ReturnVideoId} at {p.ReturnSecondsForTests}"); await Click(popOut); await Until(() => Player is null, 10_000);
            await SayLive("the main window at the return", browser); Say($"     PiPlay returned {s_main.LastRestoreForTests}, {s_main.LastReturnActionForTests}");
            await After(); SayAppLog();
        }
        async Task After()
        {
            var back = Ms; await Task.Delay(1500); await SayLive("1.5 s later", browser); await Task.Delay(6000); if (await SayLive("7.5 s later", browser) is { Plays: true }) return;
            var plays = await LivePlays(browser, 45_000); Say($"     it plays again: {(plays is null ? "not within" : "after")} {(Ms - back) / 1000.0:0.0} s"); await SayLive("then", browser);
        }
        // What PiPlay does on the way out and back, with a time of the probe's choosing and the page of its own in the Popout's place.
        async Task Returned(string how, int pauseMs, Func<Stream, Stream, int?> time)
        {
            await SayLive($"before: {how}", browser); Check("PiPlay silences the main window", await YouTubeDomBridge.SuppressPlaybackAsync(core)); await Task.Delay(pauseMs);
            var here = (await SayLive($"paused for {pauseMs / 1000} s", browser))!; var there = (await SayLive("the other page", own))!; var seconds = time(here, there);
            Say($"  == a return {how}: {seconds?.ToString() ?? "no time"}"); await s_main.ApplyReturnActionAsync(new PiPlay.Models.PlayerReturnState { VideoId = id, LastKnownSeconds = seconds, Paused = false, Muted = false }); await After();
        }
        await Until(() => Ms - opened > 120_000, 120_000); await There($"by the button, from a main window that has been open for {(Ms - opened) / 1000} s", byAuto: false);
        core.Navigate("https://www.youtube.com/feed/history"); await Task.Delay(1500); core.Navigate(url); await Task.Delay(1000); await LivePlays(browser, 45_000); opened = Ms; await There("by the button, from a page that has just begun to play", byAuto: false);
        await Returned("without a time", 20_000, (_, _) => null);
        await Returned("with the other page's moment on this page's clock", 10_000, (here, there) => (int)Math.Round((there.Told - here.Offset)!.Value));
        Window.GetWindow(own)!.Close();
        core.Navigate("https://www.youtube.com/feed/history"); await Task.Delay(1500); await Click(auto); opened = Ms; core.Navigate(url); await There("by Auto", byAuto: true);
    }
}
