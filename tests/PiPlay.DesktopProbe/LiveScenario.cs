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
          const p = location.pathname.startsWith('/shorts/') && document.querySelector('#shorts-player') || document.querySelector('#movie_player'), v = p && p.querySelector('video.html5-main-video'); if (!v) return null;
          const ask = q => { try { return q() ?? null; } catch (e) { return null; } }, end = r => r.length ? r.end(r.length - 1) : null, badge = p.querySelector('.ytp-live-badge');
          return JSON.stringify({
            documentId: location.pathname === '/watch' ? new URL(location.href).searchParams.get('v') : location.pathname.startsWith('/shorts/') ? location.pathname.split('/')[2] : null,
            id: ask(() => p.getVideoData().video_id), live: ask(() => p.getVideoData().isLive), ad: !!document.querySelector('.ad-showing,.ad-interrupting'),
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
        public string? DocumentId => X.GetProperty("documentId").GetString();
        public bool Live => X.GetProperty("live").ValueKind == JsonValueKind.True;
        public bool Vod => X.GetProperty("live").ValueKind == JsonValueKind.False;
        public bool DvrSource(string id) => Id == id && DocumentId == id && Live && Plays && MaySeek == true
            && At is >= 0 && Told is >= 0 && Head is > 0 && Head - Told >= -2;
        public bool Ad => X.GetProperty("ad").GetBoolean();
        public bool Paused => X.GetProperty("paused").GetBoolean();
        public bool HasPlayed => N("played") > 0;
        public bool Plays => !Ad && !Paused && !X.GetProperty("seeking").GetBoolean() && N("ready") > 2 && HasPlayed;
        public double? At => N("at");
        public double? Told => N("told");
        /// <summary>Seconds between now and the moment at which YouTube took in what shows.</summary>
        public double? Behind => P("ingestionTime") is > 1e9 and { } taken ? N("wall") - taken : null;
        public bool? MaySeek => Flag("allowSeeking");
        public bool? AtHead => Flag("isAtLiveHead");
        public double? Offset => P("offset");
        /// <summary>The live picture and the start of the twelve hours before it, on the player's clock, and how far its data reaches.</summary>
        public double? Head => P("seekableEnd");
        public double? Start => P("seekableStart");
        public double? Loaded => P("loaded");
        /// <summary>Where the element ends.</summary>
        public double? End => N("to");
        /// <summary>Whether YouTube's own button says that this is the live picture.</summary>
        public bool Badge => X.GetProperty("badge").GetString()?.Contains("is-livehead") == true;
        bool? Flag(string name) => X.GetProperty("progress") is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var h) && h.ValueKind is JsonValueKind.True or JsonValueKind.False ? h.GetBoolean() : null;
        public override string ToString() => FormattableString.Invariant(
            $"document {DocumentId}, player {Id}, element {At:0.0} of {N("duration"):0.0}, seekable {N("from"):0.0}-{N("to"):0.0}, buffered to {N("buffered"):0.0} | player {Told:0.0} of {N("toldDuration"):0.0}, seekable {P("seekableStart"):0.0}-{P("seekableEnd"):0.0}, at head {AtHead}, may seek {MaySeek}, offset {Offset:0.0} | behind live: wall clock {Behind:0.0}, player {P("seekableEnd") - P("current"):0.0}, duration-time {N("toldDuration") - Told:0.0} | {(Live ? "isLive" : Vod ? "not live" : "unknown")}{(Ad ? ", AD" : "")}{(Paused ? ", paused" : "")}, {(HasPlayed ? "played" : "unplayed")}, ready {N("ready")}, rate {N("rate")} | badge {X.GetProperty("badge")}");
    }

    static async Task<Stream?> LiveNow(WebView2 v) => JsonSerializer.Deserialize<string>(await Js(v, LiveLook)) is { } raw ? new Stream(JsonDocument.Parse(raw).RootElement.Clone()) : null;
    /// <summary>YouTube takes its video out of the page for a moment now and then.</summary>
    static async Task<Stream> LiveSoon(WebView2 v) { for (var i = 0; i < 50; i++) { if (await LiveNow(v) is { } s) return s; await Task.Delay(100); } throw new InvalidOperationException("the stream's video has gone"); }
    static async Task<Stream?> SayLive(string when, WebView2 v) { var s = await LiveNow(v); Say($"     {when,-34} {s?.ToString() ?? "no video"}"); File.AppendAllText(Path.Combine(s_out, "raw.txt"), $"{when}: {s?.X}{Environment.NewLine}"); return s; }
    static async Task<Stream?> LivePlays(WebView2 v, int ms) { for (var end = Environment.TickCount64 + ms; Environment.TickCount64 < end; await Task.Delay(100)) if (await LiveNow(v) is { Plays: true } s) return s; return null; }

    /// <summary>A page beside the app's own two, in a window of its own on this same hidden desktop.</summary>
    static async Task<WebView2> OwnPage(int place = -1, Size? size = null)
    {
        var v = new WebView2(); var w = new Window { Title = "own page", Left = 1000, Top = 500, Width = 900, Height = 560, ShowActivated = false, Content = v }; if (size is { } s) { (v.Width, v.Height) = (s.Width, s.Height); (w.Left, w.Top, w.SizeToContent) = (60, 60, SizeToContent.WidthAndHeight); }
        if (place >= 0) (w.Left, w.Top, w.Width, w.Height) = (place % 4 * 500, place / 4 * 340, 500, 340); w.Show();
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

    /// <summary>What the player said of a stream, page by page, each time it changed. PiPlay gives up a position for good when a stream that has played says that nobody may go back.</summary>
    static void SayWhatStreamsSay(bool mayGoBack)
    {
        static string Flags(Seen x) => System.Text.RegularExpressions.Regex.Match(x.State, @"player \S+((?: [\w-]+)*)").Groups[1].Value.Trim(); var wrong = new List<string>();
        foreach (var page in s_seen.Where(x => x.State.Length > 0).GroupBy(x => x.Page).Where(g => g.Any(x => x.State.Contains(" LIVE"))))
        {
            var all = page.OrderBy(x => x.At).ToList(); var changes = all.Where((x, i) => i == 0 || Flags(x) != Flags(all[i - 1])).ToList();
            Say($"     {page.Key}: {string.Join("; ", changes.Select(x => $"{x.At - all[0].At} ms {(Flags(x) is "" ? "says nothing" : Flags(x))}"))}");
            wrong.AddRange(changes.Where(x => Flags(x) is var f && f.Contains("no-seeking") && !f.Contains("AD") && !f.Contains("unplayed")).Select(x => $"{page.Key} after {x.At - all[0].At} ms"));
        }
        if (mayGoBack) Check("a stream in which viewers may go back never says otherwise, except during an ad", wrong.Count == 0, string.Join("; ", wrong));
    }

    /// <summary>The first of these streams that runs now and fits.</summary>
    static async Task<string?> FindStream(WebView2 v, Func<Stream, bool> fits)
    {
        // The likely ones first. A young stream is one that began today: such channels start anew every day.
        string[] pages = Wanted.EndsWith("-young") ? ["@SkyNews/live", "@LiveNOWfox/live", "@ABCNews/live", "@NBCNews/live", "@CBSNews/live", "@GBNewsOnline/live", "@FRANCE24/live", "@euronews/live", "@WION/live", "@BloombergTelevision/live"]
            : Wanted.EndsWith("-locked") ? ["@NASA/live", "watch?v=2zKW4oyYVZM", "@DWNews/live"] : ["@aljazeeraenglish/live", "@DWNews/live", "watch?v=DPBh1fYecnc", "@LofiGirl/live", "watch?v=4xDzrJKXOOY", "@SkyNews/live"];
        foreach (var page in pages) if (await StreamAt(v, page, fits, 60_000) is { } id) return id;
        return null;
    }
    /// <param name="patience">For an ad before the stream.</param>
    static async Task<string?> StreamAt(WebView2 v, string page, Func<Stream, bool> fits, int patience)
    {
        v.CoreWebView2.Navigate("https://www.youtube.com/" + page); await Task.Delay(1500); Stream? s = null; for (var end = Ms + 10_000; Ms < end && s is not { Live: true, Ad: true } and not { Live: true, Plays: true, Head: > 0 }; await Task.Delay(100)) s = await LiveNow(v);
        if (s is { Live: true } && fits(s)) s = await LivePlays(v, s.Ad ? patience : 10_000) ?? s;
        Say($"     {page}: {(s is { Live: true } ? $"runs now, {s.Id}, {s.Head / 3600:0.0} h old, {(s.Ad ? "an ad shows" : $"viewers may seek: {s.MaySeek}, offset {s.Offset:0}")}" : "no live stream now")}"); return s is { Live: true, Plays: true, Id: { } id } && fits(s) ? id : null;
    }

    /// <summary>
    /// What makes the difference. The element of a stream older than 13 hours has a clock of its own in every page, and only where viewers
    /// may go back does YouTube honour a time in the address. `live` takes such a stream, `-locked` one where they may not, `-young` a younger one.
    /// </summary>
    static bool RightKind(Stream s) => s.Ad || s.Head is > 0 && (s.Head < 46_800 ? Wanted.EndsWith("-young") : !Wanted.EndsWith("-young") && s.MaySeek == !Wanted.EndsWith("-locked"));

    // YouTube tells seconds. A time below one second leaves no whole second for the address.
    static bool OpensLive(Stream source) => !source.HasPlayed || source.Told is < 1;

    static async Task LiveScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        var lasting = Wanted == "live-long"; List<string> found = lasting ? await StreamsWithAStart(browser, 2) : await FindStream(browser, RightKind) is { } one ? [one] : []; if (found.Count == 0) { NotTested("a live stream of this kind: none was found"); return; }
        var url = $"https://www.youtube.com/watch?v={found[0]}"; long opened = 0, ends = s_seen[0].At + (lasting ? 1_160_000 : 440_000); int Left(int most) => (int)Math.Clamp(ends - Ms, 1_000, most);
        async Task<bool> Fresh(int? behind = null)
        {
            core.Navigate(YouTubeHistory); await Task.Delay(1500); core.Navigate(url); await Task.Delay(1000); opened = Ms;
            var s = await LivePlays(browser, Left(60_000));
            if (s is not { Live: true, Id: { } id } || id != VideoIn(url))
            {
                NotTested($"setup: {url} did not play", s);
                return false;
            }
            if (behind is null) return true;

            // A plain address sometimes starts hours behind. Ask for the position in the address and verify the result.
            bool Ready(Stream? x) => x is { Live: true, Plays: true, MaySeek: true } && x.Id == id
                && (behind == 0 ? x.AtHead == true : x.Head - x.Told - behind is > -15 and < 15);
            if (Ready(s)) return true;
            if (s.Head is { } head && head > behind)
            {
                core.Navigate(FormattableString.Invariant($"{url}&t={head - behind:0}s"));
                await Task.Delay(1000); opened = Ms;
                s = await LivePlays(browser, Left(60_000));
                if (Ready(s)) return true;
            }
            NotTested($"setup: expected {id} playing {behind} s behind the live picture", s);
            return false;
        }

        // Both windows are compared on the stream's own clock: the place now, less the time that has passed, plus the time for which an ad held it.
        async Task OutAndBack(string how, bool byAuto = false, int seconds = 8)
        {
            var needs = 52_000 + seconds * 1000; if (Left(needs) < needs) { NotTested(how, "no time left"); return; }
            Case(how); SayAppLog("^$"); Stream? before = null; var seen = Ms;
            if (byAuto) for (var end = Ms + 60_000; Player is null && Ms < end; await Task.Delay(30)) { if (await LiveNow(browser) is { } now) (before, seen) = (now, Ms); }
            else
            {
                before = await SayLive("the main window", browser);
                if (before is not { Live: true, Plays: true } || before.Id != VideoIn(url)) { NotTested(how, "setup: the requested stream is not playing"); return; }
                seen = Ms; await Click(popOut);
            }
            if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check($"{how}: the Popout opens", false, WhyNoPopout()); Dialog()?.Close(); return; }
            await Mute(); var p = Player!; var page = PageOf(p); var address = p.CurrentLiveUrl;
            if (await LivePlays(page, Left(200_000)) is null) { NotTested($"{how}: the Popout did not play", await LiveNow(page)); await Closed(); return; }
            var start = await SayLive("the Popout at launch", page);
            await Task.Delay(seconds * 1000);
            var there = await SayLive($"the Popout after {seconds} s", page);
            var at = Ms;
            if (there is not { Live: true, Plays: true, Told: not null } || there.Id != VideoIn(url))
            {
                NotTested(how, "the requested stream is not playing in the Popout"); await Closed(); return;
            }
            var ad = s_ads.Where(a => a.At > seen && a.Page.StartsWith("Popout")).Sum(a => a.Seconds);
            var off = there.Told - before?.Told - ((at - seen) / 1000.0 - ad);
            if (before is not { Live: true, Ad: false, Told: not null } || before.Id != there.Id)
                NotTested($"{how}: no Source position to compare", before);
            else if (OpensLive(before))
                Check($"{how}: {(before.HasPlayed ? "in the first second" : "before playback")}, the Popout shows the live picture",
                    there.AtHead == true || there.Behind < 40, FormattableString.Invariant($"{there.Behind:0} s behind it; {address}"));
            else Check($"{how}: the Popout goes on where the main window was", off is > -15 and < 15, FormattableString.Invariant($"{off:0.0} s off{(before?.Ad == true ? ", with an ad in the main window" : "")}{(ad > 0 ? $", after an ad of {ad:0} s" : "")}; {there.Behind:0} s behind the live picture, the main window {before?.Behind:0}; {address}"));
            if (byAuto)
            {
                // A stream's element may start around 46,800 regardless of the real live edge.
                // Compare the actual launch timestamp with the player's clock and the resulting picture.
                if (before is not { Live: true, Ad: false, MaySeek: true, Head: > 0, Told: not null } || before.Id != there.Id)
                    NotTested("Auto timestamp on a seekable stream", before);
                else if (!before.HasPlayed)
                {
                    // A plain URL supplies no timestamp before the player exposes the stream clock.
                    // The resulting picture was checked above. Do not infer a timestamp from it.
                    NotTested("Auto timestamp before the first played frame", address);
                }
                else
                {
                    var stamp = SecondsIn(address);
                    var expected = OpensLive(before) ? before.Head : before.Told;
                    Check("Auto uses the stream clock in its launch address",
                        stamp is { } t && Math.Abs(t - expected!.Value) <= 5,
                        $"{address}; Source player {before.Told}, edge {before.Head}, element {before.At}");
                    if (before.AtHead == true || OpensLive(before))
                        Check("Auto opens at the live edge", there.AtHead == true || there.Head - there.Told is >= -2 and < 15, there);
                }
            }
            if (lasting)
            {
                var stopped = await SayLive("the hidden main window", browser);
                if (stopped is not { Paused: true, Ad: false } || stopped.Id != there.Id || start is null || start.Id != there.Id
                    || there.Head - start.Head is not > 150 || there.Told - stopped.Head is not > 15)
                    NotTested($"{how}: stale edge return", "the target did not demonstrably move past the old edge");
                else Say(FormattableString.Invariant($"     edge advanced {there.Head - start.Head:0.0} s, target {there.Told - stopped.Head:0.0} s past the old edge"));
            }
            Say($"     PiPlay holds {p.ReturnSecondsForTests?.ToString() ?? "no time"}"); s_timeWrites.Clear(); await Click(popOut); await Until(() => Player is null, 10_000); var closed = Ms; var plays = await LivePlays(browser, Left(200_000)) is not null; var began = Ms;
            Say($"     PiPlay returned {s_main.LastRestoreForTests}, {s_main.LastReturnActionForTests}"); await Task.Delay(3000); var back = await SayLive("the main window after the return", browser); SayAppLog(); SayRecord(closed - 500, 25);
            if (!plays || back is not { Live: true, Plays: true, Told: not null } || back.Id != there.Id) { NotTested($"{how}: the main window goes on where the Popout was", $"it does not play, or an ad shows: {back}"); return; }
            var adEnded = s_ads.Where(a => a.At > closed && a.Page.StartsWith("Source")).Select(a => a.At).DefaultIfEmpty(0).Max(); off = back.Told - there.Told - (closed - at + Ms - Math.Max(adEnded, closed)) / 1000.0;
            Check($"{how}: the main window goes on where the Popout was", (off is > -15 and < 15 || back is { MaySeek: false, AtHead: true }) && (adEnded > 0 || began - closed < 5000), FormattableString.Invariant($"{off:0.0} s off{(adEnded > 0 ? $", after an ad that ran for {(adEnded - closed) / 1000.0:0} s more" : "")}; {back.Behind:0} s behind the live picture, the Popout {there.Behind:0}; it played after {(began - closed) / 1000.0:0.0} s"));
            if (adEnded > 0) return; Check($"{how}: YouTube's LIVE button says the same as in the Popout", back.Badge == there.Badge, $"Popout {there.Badge}, main window {back.Badge}");
            // A page that has stood still cuts a first jump at the live picture that it knows, and learns the new one there.
            Check($"{how}: PiPlay writes the time {(back.MaySeek != true ? "never, in a stream that cannot go back" : "once, or three times at most")}", back.MaySeek != true ? s_timeWrites.Count == 0 : s_timeWrites.Count is >= 1 and <= 3, string.Join("; ", s_timeWrites.Select(w => $"{w.At - closed} ms: {w.What}")));
        }
        if (lasting)
        {
            // While a page stands still it does not hear how far the live picture has gone (`live-far`). So the Popout has to have it for a while.
            foreach (var id in found) { url = $"https://www.youtube.com/watch?v={id}"; if (await Fresh(behind: 0)) await OutAndBack($"{id}, out for almost three minutes", seconds: 165); }
            url = $"https://www.youtube.com/watch?v={found[0]}"; if (await Fresh(behind: 120)) await OutAndBack($"{found[0]}, from a page two minutes behind the live picture, out for almost three", seconds: 165); return;
        }
        const int wait = 40; if (await Fresh()) { await Until(() => Ms - opened > wait * 1000, 120_000); await OutAndBack($"by the button, from a main window that has been open for {wait} s"); }
        if (await Fresh()) await OutAndBack("by the button, from a page that has just begun to play");
        // Auto looks four times a second. Whether it takes the stream before or after that one has begun is chance.
        for (var i = 1; i <= 3 && (i == 1 || Left(60_000) == 60_000); i++) { await SetAuto(false); core.Navigate("https://www.youtube.com/feed/history"); await Task.Delay(1500); await SetAuto(true); core.Navigate(url); await OutAndBack($"by Auto, {i}", byAuto: true); }
        await Task.Delay(5000); SayWhatStreamsSay(mayGoBack: !Wanted.EndsWith("-locked"));
    }
}
