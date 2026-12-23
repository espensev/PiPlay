using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using PiPlay;

/// <summary>
/// What happened in the pages, in order, for live and offline pages alike. It only reads and listens. A failing check prints the lines
/// that led to it. PiPlay's writes come from its own fields; the offline page, whose setters can be wrapped, tells them as well.
/// </summary>
internal static partial class Program
{
    const string Recorder = """
        (() => {
          if (window.top !== window || window.__rec) return; const host = window.chrome.webview;
          const r1 = x => Number.isFinite(x) ? Math.round(x * 10) / 10 : '-'; let last = '', at = -1, place = null, calm = null, ads = null, before = performance.now(), stood = 0, marks = null, looks = 0, active = false;
          const look = () => {
            FOUND
            const id = ask(() => p.getVideoData().video_id), told = ask(() => p.getCurrentTime()), rate = v && ask(() => p.getPlaybackRate()), s = v && v.seekable, ad = !!p && p.matches('.ad-showing,.ad-interrupting');
            const live = ask(() => p.getVideoData().isLive) ? ask(() => p.getProgressState()) || {} : null, stream = live ? ` LIVE${live.allowSeeking ? ' may-seek' : ' no-seeking'}${live.isAtLiveHead ? ' at-head' : ''}` : '';
            const who = `${new URLSearchParams(location.search).get('v') || location.pathname}, player ${id}${stream}${ad ? ' AD' : ''}${v && v.played.length ? '' : ' unplayed'}`;
            return { key: [who, v && Math.min(v.readyState, 3), v && v.paused, rate].join(), at: v ? v.currentTime : -1, told, ad, paused: !!v && v.paused && v.played.length > 0, length: v ? v.duration : 0, plain: !!v && !ad && v.played.length > 0 && told !== null,
              text: v ? `${who}  ready ${v.readyState}${v.seeking ? ' seeking' : ''}${v.paused ? ' paused' : ''}  t=${r1(v.currentTime)} told=${r1(told)}${live ? ` head=${r1(live.seekableEnd)}` : ''} x${v.playbackRate}${rate === v.playbackRate ? '' : ` (the player says ${rate})`}  seekable ${s.length ? r1(s.start(0)) + '-' + r1(s.end(s.length - 1)) : 'nothing'}` : who };
          };
          const tell = (what, now = look(), of = null) => { host.postMessage(JSON.stringify(['probe', Date.now(), what, now.text, of && [of.paused, of.muted]])); };
          window.__rec = tell; tell('a new document');
          const timer = setInterval(() => {
            const now = look(), jump = Math.abs(now.at - at) > 1.5 || Math.abs((now.told ?? -1) - (place ?? -1)) > 1.5;
            if (now.key !== last || jump) tell(now.key !== last ? 'now' : 'jumps', now); else if (now.plain) calm = now;
            last = now.key; at = now.at; place = now.told;
            // PiPlay's own marks, while a returned position waits. One document has them once, and their count only grows.
            const w = window.__piplayWait || null, id = w && w.id, count = w ? w.looks : 0;
            if (id !== marks) tell(w ? `PiPlay begins to look: look ${count}` : `PiPlay looks no more, after look ${looks}`); else if (count < looks) tell(`PiPlay counts again from ${count}, after look ${looks}`);
            marks = id; looks = count;
            // What the browser takes for the user's own doing (IsUserInitiated) hangs on this, for five seconds after a press.
            const pressed = !!navigator.userActivation && navigator.userActivation.isActive; if (pressed !== active) tell(pressed ? 'the page counts as pressed' : 'the page no longer counts as pressed', now); active = pressed;
            // An ad: where the player says that its video stands meanwhile, and where that one goes on.
            const time = performance.now(), passed = time - before; before = time;
            if (now.ad) {
              ads ||= { since: time, low: now.told, high: now.told, held: 0, stood };
              ads.low = Math.min(ads.low, now.told); ads.high = Math.max(ads.high, now.told); ads.length = now.length; if (now.paused) ads.held += passed;
            } else if (ads) {
              const s = ms => r1(ms / 1000) + ' s', a = ads; ads = null;
              tell(`an ad is over: it showed for ${s(time - a.since)}, the last one is ${r1(a.length)} s long, paused for ${s(a.held)}, the video before it for ${s(a.stood)}; meanwhile the player told ${r1(a.low)}${a.high - a.low > .05 ? ' to ' + r1(a.high) : ' all the time'}, now ${r1(now.told)}`);
              for (const ms of [250, 500, 1000, 2000]) setTimeout(() => tell(`${ms} ms after the ad`), ms);
            } else if (now.paused) stood += passed;
          }, 16);
          window.addEventListener('pagehide', () => { tell('the page is left'); clearInterval(timer); }, true);
          // The element has moved. When does the player tell the new place, on its own clock?
          document.addEventListener('seeking', () => {
            const began = performance.now(), target = look(); if (!calm || !target.plain) return; const want = target.at + calm.told - calm.at;
            const ask = () => {
              const told = look().told, ms = performance.now() - began, there = Math.abs(told - want) < 1; if (!there && ms < 3000) return void setTimeout(ask, 2);
              tell(`getCurrentTime() ${there ? `follows after ${Math.round(ms)} ms` : `has not followed within 3 s: it wants ${r1(want)}`}`);
            }; ask();
          }, true);
          for (const e of ['seeking', 'seeked', 'ratechange', 'play', 'playing', 'pause', 'emptied', 'loadstart', 'volumechange']) document.addEventListener(e, x => { if (x.target instanceof HTMLMediaElement) tell(e, look(), x.target); }, true);
          const where = e => e && e.tagName ? e.tagName.toLowerCase() + (e.id ? '#' + e.id : '') + [...e.classList].slice(0, 2).map(c => '.' + c).join('') : 'the page';
          for (const e of ['pointerdown', 'pointerup', 'click', 'keydown']) window.addEventListener(e, x => {
            if (x.isTrusted) tell(e === 'keydown' ? `key ${x.shiftKey ? 'Shift+' : ''}${x.key} (${x.code}, ${x.keyCode}) on ${where(x.target)}` : `${e}${x.button ? ' ' + x.button : ''} on ${where(x.target)}`);
          }, true);
        })()
        """;

    /// <param name="Of">For an event of a video element: whether that one is paused and muted.</param>
    sealed record Seen(long At, string Page, string What, string State, MediaState? Of = null);
    sealed record MediaState(bool Paused, bool Muted);
    static readonly List<Seen> s_seen = [];
    static readonly Dictionary<string, int> s_documents = [];
    /// <summary>Every ad that is over: when it ended, in which window, and how long it showed.</summary>
    static readonly List<(long At, string Page, double Seconds)> s_ads = [];
    static long s_since;
    static long Ms => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>Something that the probe or PiPlay did.</summary>
    static void Note(string what) => s_seen.Add(new(Ms, "-", what, ""));
    /// <summary>A new case. What a failing check prints begins here.</summary>
    static void Case(string what) { Say("  == " + what); s_since = Ms; Note(what); }

    static void Record(CoreWebView2 core, string page)
    {
        // WebView2's own channel for messages from a page. PiPlay drops these: it takes an object of its own, and this is a list.
        core.WebMessageReceived += (_, e) =>
        {
            string raw; try { raw = e.TryGetWebMessageAsString(); } catch (ArgumentException) { return; }
            if (!raw.StartsWith("[\"probe\",")) return; using var line = JsonDocument.Parse(raw); var x = line.RootElement; var what = x[2].GetString()!;
            if (what == "a new document") s_documents[page] = s_documents.GetValueOrDefault(page) + 1;
            if (System.Text.RegularExpressions.Regex.Match(what, @"^an ad is over: it showed for ([\d.]+) s") is { Success: true } ad) s_ads.Add((x[1].GetInt64(), page, double.Parse(ad.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
            s_seen.Add(new(x[1].GetInt64(), $"{page} {s_documents.GetValueOrDefault(page)}", what, x[3].GetString()!, x[4].ValueKind == JsonValueKind.Array ? new(x[4][0].GetBoolean(), x[4][1].GetBoolean()) : null));
        };
        core.NavigationStarting += (_, e) => Note($"{page}: goes to {e.Uri}{(e.IsUserInitiated ? ", as if somebody had pressed" : "")}"); core.ContentLoading += (_, _) => Note($"{page}: ContentLoading"); core.NavigationCompleted += (_, e) => Note($"{page}: the page has loaded{(e.IsSuccess ? "" : ", in vain")}");
        _ = Listen(core, page);
    }

    static readonly Dictionary<string, string> s_recorders = [];
    /// <summary>Puts the recorder into every page that this window opens from now on.</summary>
    static async Task Listen(CoreWebView2 core, string page) => s_recorders[page] = await core.AddScriptToExecuteOnDocumentCreatedAsync(Recorder.Replace("FOUND", Found));

    /// <summary>When PiPlay wrote a returned time, and from where to where.</summary>
    static readonly List<(long At, string What)> s_timeWrites = [];

    /// <summary>Notes every change of what PiPlay still wants to write into the main window, and of what it wrote.</summary>
    static void WatchPiPlaysWrites()
    {
        const BindingFlags own = BindingFlags.Instance | BindingFlags.NonPublic; var waits = typeof(MainWindow).GetField("_lateSeek", own); var was = ""; string? wrote = null;
        new DispatcherTimer(TimeSpan.FromMilliseconds(8), DispatcherPriority.Send, (_, _) =>
        {
            var late = waits?.GetValue(s_main); var fields = late?.GetType().GetFields(own).Where(f => !f.IsDefined(typeof(CompilerGeneratedAttribute)) && f.Name is not ("_last" or "_began" or "_saidWhy") && f.FieldType.IsValueType && f.GetValue(late) is not (null or false or 0)).ToList();
            var now = fields is null ? "wants nothing" : "still wants " + string.Join(", ", fields.Select(f => $"{f.Name.TrimStart('_')} {Convert.ToString(f.GetValue(late), System.Globalization.CultureInfo.InvariantCulture)}")); if (now == was) return; was = now; Note("PiPlay " + now);
            var written = fields?.FirstOrDefault(f => f.Name is "_sentTime" or "_written")?.GetValue(late)?.ToString(); if (written is not null && written != wrote) s_timeWrites.Add((Ms, written)); wrote = written;
        }, Dispatcher.CurrentDispatcher).Start();
    }

    /// <summary>How long the player took to tell the new place after its video had been moved. PiPlay looks 250 ms after a write.</summary>
    static void SayFollows()
    {
        foreach (var g in s_seen.Where(x => x.What.StartsWith("getCurrentTime()")).GroupBy(x => x.State.Contains(" LIVE") ? "a live stream" : "a video"))
            Say($"     {g.Key}, moved {g.Count()} times: getCurrentTime() {string.Join(", ", g.GroupBy(x => x.What[17..]).OrderByDescending(x => x.Count()).Select(x => x.Count() == 1 ? x.Key : $"{x.Count()} x {x.Key}"))}");
    }

    /// <summary>What the player calls its speed, against the element's. PiPlay sets the element's.</summary>
    static void SaySpeeds()
    {
        var all = s_seen.Select(x => System.Text.RegularExpressions.Regex.Match(x.State, @" x([\d.]+)(?: \(the player says (.+?)\))?  ")).Where(m => m.Success).GroupBy(m => (Element: m.Groups[1].Value, Player: m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value)).Where(g => g.Key is not ("1", "1"));
        if (all.Any()) Say($"     speeds of the element and, by its own word, of the player: {string.Join(", ", all.OrderByDescending(g => g.Count()).Select(g => $"{g.Key.Element} and {g.Key.Player} ({g.Count()} lines)"))}");
    }

    /// <summary>Every ad that ended: where the video stood during it and went on after it, and what PiPlay said then. YouTube also ends one when its page is left, which tells little.</summary>
    static void SayAds()
    {
        foreach (var x in s_seen.Where(x => x.What.StartsWith("an ad is over")).OrderBy(x => x.At).ToList())
        {
            var left = s_seen.Any(y => y.Page == x.Page && y.What == "the page is left" && y.At - x.At is >= 0 and < 500);
            Say($"     {x.Page}, {(x.State.Contains(" LIVE") ? "a live stream" : "a video")}: {x.What}{(left ? "   [only because its page was being left]" : "")}"); if (left) continue;
            foreach (var y in s_seen.Where(y => y.At > x.At - 100 && y.At <= x.At + 2100 && (y.Page == x.Page && y != x || x.Page.StartsWith("Source") && y.Page == "-")).OrderBy(y => y.At).Take(24)) Say($"     {y.At - x.At,6} ms  {y.What,-34} {y.State}");
            foreach (var l in ReadShared(PiPlay.Services.AppPaths.LogFile)) if (l.Length > 23 && DateTime.TryParse(l[..23], System.Globalization.CultureInfo.InvariantCulture, out var at) && new DateTimeOffset(at).ToUnixTimeMilliseconds() - x.At is >= -100 and <= 2100 and var ms) Say($"     {ms,6} ms  PiPlay's log: {l[24..]}");
        }
    }

    /// <summary>The record from a moment on, at most this many of its last lines. Times count from <paramref name="zero"/>.</summary>
    static void SayRecord(long from, int most = 60, long? zero = null)
    {
        var lines = s_seen.Where(x => x.At >= from).OrderBy(x => x.At).ToList(); if (lines.Count > most) Say($"          ({lines.Count - most} earlier lines left out)");
        foreach (var x in lines.TakeLast(most)) Say($"     {x.At - (zero ?? from),6} ms  {x.Page,-9} {x.What,-34} {x.State}{(x.Of is { } of && x.What is "volumechange" or "play" or "playing" or "pause" ? $"  {(x.Of!.Muted ? "muted" : "with sound")}" : "")}");
    }
}
