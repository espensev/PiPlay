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
          const r1 = x => Number.isFinite(x) ? Math.round(x * 10) / 10 : '-'; let last = '', at = -1, place = null, calm = null;
          const look = () => {
            FOUND
            const id = ask(() => p.getVideoData().video_id), told = ask(() => p.getCurrentTime()), s = v && v.seekable, ad = !!p && p.matches('.ad-showing,.ad-interrupting');
            const live = ask(() => p.getVideoData().isLive) ? ask(() => p.getProgressState()) || {} : null, stream = live ? ` LIVE${live.allowSeeking ? ' may-seek' : ' no-seeking'}${live.isAtLiveHead ? ' at-head' : ''}` : '';
            const who = `${new URLSearchParams(location.search).get('v') || location.pathname}, player ${id}${stream}${ad ? ' AD' : ''}${v && v.played.length ? '' : ' unplayed'}`;
            return { key: [who, v && Math.min(v.readyState, 3), v && v.paused].join(), at: v ? v.currentTime : -1, told, plain: !!v && !ad && v.played.length > 0 && told !== null,
              text: v ? `${who}  ready ${v.readyState}${v.seeking ? ' seeking' : ''}${v.paused ? ' paused' : ''}  t=${r1(v.currentTime)} told=${r1(told)} x${v.playbackRate}  seekable ${s.length ? r1(s.start(0)) + '-' + r1(s.end(s.length - 1)) : 'nothing'}` : who };
          };
          const tell = (what, now = look(), of = null) => { host.postMessage(JSON.stringify(['probe', Date.now(), what, now.text, of && [of.paused, of.muted]])); };
          window.__rec = tell; tell('a new document');
          setInterval(() => {
            const now = look(), jump = Math.abs(now.at - at) > 1.5 || Math.abs((now.told ?? -1) - (place ?? -1)) > 1.5;
            if (now.key !== last || jump) tell(now.key !== last ? 'now' : 'jumps', now); else if (now.plain) calm = now;
            last = now.key; at = now.at; place = now.told;
          }, 16);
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
            s_seen.Add(new(x[1].GetInt64(), $"{page} {s_documents.GetValueOrDefault(page)}", what, x[3].GetString()!, x[4].ValueKind == JsonValueKind.Array ? new(x[4][0].GetBoolean(), x[4][1].GetBoolean()) : null));
        };
        core.ContentLoading += (_, _) => Note($"{page}: ContentLoading"); core.NavigationCompleted += (_, e) => Note($"{page}: the page has loaded{(e.IsSuccess ? "" : ", in vain")}");
        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(Recorder.Replace("FOUND", Found));
    }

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

    /// <summary>The record from a moment on, at most this many of its last lines. Times count from <paramref name="zero"/>.</summary>
    static void SayRecord(long from, int most = 60, long? zero = null, long to = long.MaxValue)
    {
        var lines = s_seen.Where(x => x.At >= from && x.At <= to).OrderBy(x => x.At).ToList(); if (lines.Count > most) Say($"          ({lines.Count - most} earlier lines left out)");
        foreach (var x in lines.TakeLast(most)) Say($"     {x.At - (zero ?? from),6} ms  {x.Page,-9} {x.What,-34} {x.State}{(x.Of is { } of && x.What is "volumechange" or "play" or "playing" or "pause" ? $"  {(x.Of!.Muted ? "muted" : "with sound")}" : "")}");
    }
}
