using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// The probe's own page, which the real app opens in the real browser at addresses of www.youtube.com. Every request is answered here
/// and the browser cannot look up a name, so nothing of it reaches the network. It has what PiPlay's scripts and a visitor use, and does
/// what was measured on YouTube (issue #92, section 7): the address changes before the player, the page itself moves a video to its
/// start, an ad plays in the same element on a clock of its own, and keys work anywhere. The test decides when things happen.
/// </summary>
internal static partial class Program
{
    const string One = "OFFLINE0001", Two = "OFFLINE0002";
    /// <summary>What the next page of a window does, as an object of the page's own language. See <c>plan</c> in the page.</summary>
    static readonly Dictionary<string, string> s_plans = new() { ["Source"] = "{}", ["Popout"] = "{}" };
    /// <summary>The page's last resource. Until it has come, the page has not finished loading.</summary>
    static TaskCompletionSource s_lastResource = Loaded();
    static TaskCompletionSource Loaded() { var there = new TaskCompletionSource(); there.SetResult(); return there; }
    static int s_round;
    static long s_epoch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();   // when the streams of this run had the age that the plan gives them

    static void Serve(CoreWebView2 core, string page)
    {
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += async (_, e) =>
        {
            var answer = e.GetDeferral(); var path = new Uri(e.Request.Uri).AbsolutePath;
            try
            {
                if (path == "/offline/last") await s_lastResource.Task;
                var html = path.StartsWith("/offline") || path.EndsWith(".ico") ? "" : OfflineHtml.Replace("PLAN", s_plans[page]).Replace("ROUND", (++s_round).ToString()).Replace("EPOCH", s_epoch.ToString());
                e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), html == "" ? 204 : 200, "OK", "Content-Type: text/html; charset=utf-8"); answer.Complete();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ObjectDisposedException) { }   // the window has gone meanwhile
        };
    }

    const string OfflineHtml = """
        <!doctype html><meta charset="utf-8"><title>OFFLINE page of the probe - YouTube</title>
        <style>
          * { margin: 0 } body { font: 14px sans-serif } h1 { position: absolute; left: 700px; top: 10px; color: #c00 }
          #movie_player { position: absolute; left: 0; top: 0; width: 640px; height: 400px; background: #223; color: #fff } video { width: 640px; height: 250px; display: block }
          .ytp-progress-bar-container { position: absolute; left: 0; top: 260px; width: 600px; height: 20px; background: #456 } .ytp-progress-bar { height: 20px }
          #cover { position: absolute; left: 0; top: 250px; width: 640px; height: 36px }
          .ytp-next-button { position: absolute; left: 0; top: 290px } .ytp-fullscreen-button { position: absolute; left: 60px; top: 290px } .ytp-live-badge { position: absolute; left: 440px; top: 290px }
          .ytp-play-button { position: absolute; left: 500px; top: 290px } .ytp-skip-ad-button { position: absolute; left: 560px; top: 290px } .ytp-volume-panel { position: absolute; left: 0; top: 330px; width: 80px; height: 20px; background: #654 }
          .ytp-settings-menu { position: absolute; left: 120px; top: 285px; width: 300px; background: #333 } .ytp-menuitem { height: 22px } .ytp-speedslider { width: 260px }
          #related { position: absolute; left: 700px; top: 80px } #transcript, #chapter { position: absolute; left: 0; top: 420px; width: 200px; height: 20px } #chapter { left: 300px } #more { height: 3000px }
        </style>
        <h1>OFFLINE</h1>
        <div id="movie_player" class="html5-video-player" tabindex="-1">
          <video class="html5-main-video"></video>
          <div class="ytp-progress-bar-container"><div class="ytp-progress-bar" role="slider" tabindex="0"></div></div>
          <div id="cover" hidden></div>
          <button class="ytp-next-button">Next</button><button class="ytp-fullscreen-button">Full</button><button class="ytp-live-badge" hidden>LIVE</button><button class="ytp-play-button">Play</button><button class="ytp-skip-ad-button" hidden>Skip</button>
          <div class="ytp-volume-panel" role="slider" tabindex="0">volume</div>
          <div class="ytp-popup ytp-settings-menu">
            <div class="ytp-menuitem" role="menuitemradio" tabindex="0" data-speed="1">Normal</div><div class="ytp-menuitem" role="menuitemradio" tabindex="0" data-speed="2">2</div>
            <input class="ytp-speedslider" role="slider" type="range" min="0.25" max="2" step="0.05" value="1">
          </div>
        </div>
        <div id="related"><a href="/watch?v=OFFLINE0002">another video</a></div>
        <div id="transcript" role="button">15:00 a line of the transcript</div><a id="chapter" href="CHAPTER">12:34 a chapter</a><div id="more"></div><img src="/offline/last?ROUND" alt="">
        <script>
        // ms until the player has its video, for which that one plays before its first data comes, until data comes from a wanted place, and until the player follows a new address; and what differs from an ordinary page
        const plan = Object.assign({ opens: 30, empty: 0, buffer: 60, follows: 300, ad: false, adAtLook: false, player: true, deaf: false, stubborn: 0, name: null, live: null }, PLAN);
        // A live stream, as measured (seconds): how old it is, whether viewers may go back 12 hours, and how long this page has been open. All pages share the
        // stream's own clock, which the player tells and `t` in an address means. Past 13 hours of age the element has another one: 46,800 at the head when a page opens.
        // YouTube begins some pages at the first second that viewers may go back to (`first`), without a word in the address. And a page that stands still does not hear how far the
        // live picture has gone. It cuts every jump at the last one it knows, and learns the new one as the next data comes: after a jump, or after 2.5 seconds of playing.
        const live = plan.live && Object.assign({ age: 8840000, dvr: true, open: 0, first: false }, plan.live); let epoch = EPOCH; const head = () => live.age + (Date.now() - epoch) / 1000, offset = live ? Math.max(0, head() - live.open - 46800) : 0;
        const $ = s => document.querySelector(s), P = $('#movie_player'), V = P.querySelector('video'), proto = HTMLMediaElement.prototype;
        // The element of a stream ends one hour past the live picture at which its page has opened, and one that YouTube began at the start an hour past that. The browser
        // cuts a longer jump there; then the page goes on for another hour.
        const atTheStart = !!live && live.dvr && live.first && !/[?&](t|start)=/.test(location.search); let length = !live ? 1200 : atTheStart ? 0 : head() - offset + 3600, grows = () => { }; const reaches = s => { if (live) length = Math.max(length, s + 3600); grows(); };
        const T = Object.getOwnPropertyDescriptor(proto, 'currentTime'), R = Object.getOwnPropertyDescriptor(proto, 'playbackRate');
        const startOf = q => { const t = parseFloat(q.get('t') || q.get('start')) || 0; return !live ? t : (live.dvr && t || atTheStart ? Math.min(head(), Math.max(t, head() - 43200, 0)) : head()) - offset; }, here = () => new URLSearchParams(location.search);
        let video = here().get('v'), own = startOf(here()), ad = false, volume = 50, silenced = 0, rate = 1;
        const el = () => T.get.call(V), played = () => V.played.length > 0, play = () => proto.play.call(V).catch(() => { }), pause = () => proto.pause.call(V);

        // --- PiPlay. The page itself uses the setters above, so whoever comes here is PiPlay. A test can act right after its look or its write.
        const sim = window.sim = { round: ROUND, writes: [], adPauses: 0, onLook: null, onWrite: null, buffer: plan.buffer, deaf: plan.deaf, stubborn: plan.stubborn, name: plan.name };
        const then = when => { const act = sim[when]; if (act) { sim[when] = null; Promise.resolve().then(act); } };
        const writes = (what, x, set) => { sim.writes.push(`${what} ${x}${ad ? ' DURING AN AD' : ''}`); set.call(V, x); if (window.__rec) window.__rec(`PiPlay sets the ${what} to ${x}`); then('onWrite'); };
        Object.defineProperty(V, 'currentTime', { get: el, set(x) { writes('time', x, T.set); } });
        Object.defineProperty(V, 'playbackRate', { get: () => R.get.call(V), set(x) { writes('speed', x, R.set); } });
        V.closest = s => { then('onLook'); return Element.prototype.closest.call(V, s); };   // only PiPlay asks the video for its player
        V.pause = () => { if (ad) sim.adPauses++; silenced ||= performance.now(); if (performance.now() - silenced < sim.stubborn) return; pause(); };

        P.getVideoData = () => ({ video_id: sim.name || video, isLive: !!live, title: 'OFFLINE' }); P.getCurrentTime = () => told() + offset; P.getDuration = () => length + offset; P.getPlaybackRate = () => rate;   // it knows nothing of a speed that the element got from outside
        const toHead = () => { if (live) seekTo(head() - offset); }, asked = what => { sim.writes.push(`${what}${ad ? ' DURING AN AD' : ''}`); if (window.__rec) window.__rec(`PiPlay asks the player for the ${what}`); };   // the page itself does not call these two
        let known = 0, stale = false; const hears = () => { if (live && !V.paused && !stale) known = head(); return known; }; setInterval(hears, 50);
        P.seekTo = s => { asked(`time ${s}`); seekTo(live ? Math.min(hears(), Math.max(head() - 43200, 0, s)) - offset : s); then('onWrite'); }; P.seekToLiveHead = () => { asked('time of the live picture'); toHead(); then('onWrite'); };
        // While an ad shows, this one tells of the ad, and only this one. A test can let it do so for a moment longer.
        sim.passes = s => { epoch -= s * 1000; };   // so much time goes by for a stream. Every page of it has to be told
        let adsWord = 0; P.getProgressState = () => ad || performance.now() < adsWord ? { current: el(), offset: 0, allowSeeking: false, isAtLiveHead: false, ingestionTime: null, seekableStart: 0, seekableEnd: V.duration }
          : ({ current: told() + offset, offset, allowSeeking: !live || live.dvr, isAtLiveHead: !!live && behind() < 12, ingestionTime: live ? Date.now() / 1000 - 18 - behind() : null, seekableStart: live ? head() - 43200 : 0, seekableEnd: live ? Math.max(hears(), told() + offset) : length });
        const behind = () => live ? head() - offset - told() : 0;
        P.getPlayerState = () => V.readyState === 0 ? -1 : V.readyState < 3 || V.seeking ? 3 : V.paused ? 2 : 1;

        // --- YouTube's seek timeline, read from its player script. A: the wanted place, told at once. B: where to go on. C: a seek is under way.
        // native: it came from the element. given: what the element got. Data is loaded for the wanted place only.
        let A = NaN, B = 0, C = false, native = false, given = NaN, load = () => { };
        const told = () => ad ? own : !isNaN(A) ? A : V.readyState > 0 && el() > 0 ? el() : B || 0;
        function seekTo(s) { if (C && Math.abs(s - A) <= .005) return; A = B = s; C = true; reaches(s); load(s); apply(); }
        function apply() {
          if (!C || ad || V.readyState === 0 || isNaN(A) || Math.abs(given - A) < .005) return;
          if (Math.abs(el() - A) < .005) return ends(); if (V.duration < A) return;   // the element gets there as soon as it reaches that far
          T.set.call(V, A); given = A; native = false;
        }
        function ends() { A = given = NaN; C = native = false; }
        V.addEventListener('seeking', () => {
          if (ad || C && !(native && el() !== A)) return; const f = el(); given = f; if (!live || f + offset <= hears() + 5) { seekTo(f); native = true; return; }
          A = B = f; C = native = true; reaches(f); setTimeout(() => { if (A === f) seekTo(known - offset); }, 100);   // beyond the live picture that it knows: told at once, and taken back
        });
        V.addEventListener('seeked', () => { if (!ad && C) ends(); });
        // A stream in which nobody may go back moves to the live picture by itself when it is played again after more than ten seconds. A seek under way would hang it.
        V.addEventListener('play', () => setTimeout(() => { if (live && !live.dvr && !ad && !C && behind() > 10) seekTo(head() - offset); }, 600));
        for (const e of ['loadedmetadata', 'progress', 'durationchange']) V.addEventListener(e, apply);
        V.addEventListener('pause', () => { if (live && !ad) { known = Math.max(known, told() + offset + 4); stale = true; } });   // its data comes in pieces of five seconds
        V.addEventListener('play', () => setTimeout(() => { if (!V.paused) stale = false; }, 2500));

        const frames = n => { const b = new Uint8Array(104 * n); for (let i = 0; i < n; i++) b.set([0xFF, 0xFB, 0x10, 0xC4], i * 104); return b; };   // silent MP3, 26 ms each
        /** The player loads its video and moves it to its start. */
        function opens(playing = true) {
          const ms = new MediaSource(), from = performance.now() + (playing ? plan.empty : 0); let sb, timer = 0; const jobs = [];
          grows = () => { if (sb && !sb.updating && ms.readyState === 'open' && ms.duration < length) ms.duration = length; };
          const next = () => { if (ms.readyState !== 'open') return; grows(); const wait = from - performance.now(); if (wait > 0) return void setTimeout(next, wait); if (sb && !sb.updating && jobs.length) { const [at, n] = jobs.shift(); sb.timestampOffset = at; sb.appendBuffer(frames(n)); } };
          ends(); B = 0; load = s => { clearTimeout(timer); if (live && !live.dvr && head() - offset - s > 60) return; timer = setTimeout(() => { jobs.push([s, 2300]); next(); stale = false; known = head(); }, sim.buffer); };
          ms.addEventListener('sourceopen', () => { ms.duration = length; sb = ms.addSourceBuffer('audio/mpeg'); sb.addEventListener('updateend', next); jobs.push([own || .01, 2]); next(); }, { once: true });
          seekTo(own || .01); V.src = URL.createObjectURL(ms); if (playing) play();
        }
        /** The address changes at once; the player goes on with the video before for a moment. */
        function opensAnother(id, start) {
          history.pushState({}, '', `/watch?v=${id}${start ? `&t=${start}s` : ''}`);
          setTimeout(() => { video = id; own = start; if (ad) mark(ad = false); V.removeAttribute('src'); V.load(); opens(); }, plan.follows);
        }

        // --- An ad, in the same element
        function wav(seconds) {
          const rate = 4000, m = rate * seconds, b = new Uint8Array(44 + m).fill(128), d = new DataView(b.buffer), s = (o, t) => [...t].forEach((c, i) => b[o + i] = c.charCodeAt(0));
          s(0, 'RIFF'); d.setUint32(4, 36 + m, true); s(8, 'WAVEfmt '); d.setUint32(16, 16, true); d.setUint16(20, 1, true); d.setUint16(22, 1, true);
          d.setUint32(24, rate, true); d.setUint32(28, rate, true); d.setUint16(32, 1, true); d.setUint16(34, 8, true); s(36, 'data'); d.setUint32(40, m, true);
          return URL.createObjectURL(new Blob([b], { type: 'audio/wav' }));
        }
        const mark = on => { for (const c of ['ad-showing', 'ad-interrupting']) P.classList.toggle(c, on); $('.ytp-skip-ad-button').hidden = !on; };
        sim.inputAd = (marker, on) => P.classList.toggle(marker, on);
        sim.adStarts = () => { const on = !V.paused || !V.src; own = V.src ? told() : own; mark(ad = true); V.src = wav(60); if (on) play(); };
        sim.adEnds = (buffer, ahead = 0, lingers = 0) => { own += ahead; adsWord = performance.now() + lingers; if (buffer) sim.buffer = buffer; const on = !V.paused; V.removeAttribute('src'); V.load(); mark(ad = false); opens(on); };

        // --- Presses and keys, as YouTube's page and player take them
        const plays = () => { if (V.paused) play(); else pause(); };
        const speed = r => { r = Math.min(2, Math.max(.25, Math.round(r * 100) / 100)); if (!ad) R.set.call(V, rate = r); };
        function hot(e) {
          const c = e.keyCode, by = s => { if (!ad) seekTo(Math.max(0, told() + s)); return true; };
          if (c === 74) return by(-10); if (c === 76) return by(10);
          if (c === 37 || c === 39) { if (!e.ctrlKey) by(c === 37 ? -5 : 5); return true; }
          if (c === 32 || c === 75) { plays(); return true; }
          if (c === 77) { V.muted = !V.muted; return true; } if (c === 70) return true;   // full screen, which this page only pretends
          if ((c === 190 || c === 188) && e.shiftKey) { speed(R.get.call(V) + (c === 190 ? .25 : -.25)); return true; }
          const n = c >= 48 && c <= 57 ? c - 48 : c >= 96 && c <= 105 ? c - 96 : null; if (n !== null && !e.shiftKey && !e.ctrlKey && !e.altKey) { if (!ad) seekTo(n * length / 10); return true; }
          return false;
        }
        $('.ytp-volume-panel').addEventListener('keydown', e => { const c = e.keyCode, to = c === 37 ? volume - 5 : c === 39 ? volume + 5 : c === 36 ? 0 : c === 35 ? 100 : null; if (to !== null) { volume = to; e.preventDefault(); } });
        $('.ytp-speedslider').addEventListener('input', e => speed(+e.target.value));
        $('.ytp-settings-menu').addEventListener('keydown', e => { if ((e.keyCode === 37 || e.keyCode === 39) && e.target.tagName !== 'INPUT') e.preventDefault(); });   // one menu back
        for (const row of document.querySelectorAll('.ytp-menuitem')) row.addEventListener('click', () => speed(+row.dataset.speed));
        P.addEventListener('keydown', e => {
          if (e.altKey || e.ctrlKey || e.metaKey || e.defaultPrevented || e.target.tagName === 'INPUT') return; let took = false;
          if ((e.keyCode === 32 || e.keyCode === 13) && (e.target.getAttribute('role') || '').startsWith('menuitem')) { e.target.click(); took = true; }   // the player clicks the row itself
          else if (e.keyCode === 36 || e.keyCode === 35) { if (!ad) seekTo(e.keyCode === 36 ? 0 : length - .5); took = true; }
          if (took || hot(e)) e.preventDefault();
        });
        document.addEventListener('keydown', e => { if (e.target.tagName !== 'INPUT' && !e.defaultPrevented && !(e.altKey || e.metaKey) && hot(e)) e.preventDefault(); });
        $('.ytp-progress-bar-container').addEventListener('mousedown', e => {
          if (e.button !== 0 || ad || sim.deaf) return; const to = e.offsetX / 600 * length, on = !V.paused; seekTo(to); if (on) pause();
          addEventListener('mouseup', () => { seekTo(to); if (on) play(); }, { once: true });
        });
        P.addEventListener('contextmenu', e => e.preventDefault());   // YouTube has a menu of its own
        $('.ytp-next-button').addEventListener('click', () => opensAnother('OFFLINE0009', 0));
        $('.ytp-play-button').addEventListener('click', plays); $('.ytp-skip-ad-button').addEventListener('click', () => { sim.adEnds(60); play(); });   // a skipped ad gives way to a video that plays
        $('.ytp-live-badge').hidden = !live; $('.ytp-live-badge').addEventListener('click', () => { if (!ad) toHead(); });
        $('#transcript').addEventListener('click', () => { if (!ad) seekTo(900); });
        $('#chapter').href = `/watch?v=${video}&t=754s`;
        document.addEventListener('click', e => {
          const a = e.target.closest('a[href]'); if (!a) return; e.preventDefault(); const q = new URL(a.href).searchParams;
          if (q.get('v') !== video) opensAnother(q.get('v'), startOf(q)); else if (!ad) seekTo(startOf(q));
        });

        Object.assign(sim, {
          seekTo, speed, play, pause, played, busy: ms => { const end = performance.now() + ms; while (performance.now() < end); },
          restarts: () => { V.muted = false; play(); },
          now: () => ({ at: played() && !ad ? el() : told(), speed: R.get.call(V), plays: !ad && !V.paused && !V.seeking && V.readyState > 2, started: V.readyState > 0, played: played(), paused: V.paused, muted: V.muted, ad, clock: el(), video, writes: sim.writes, adPauses: sim.adPauses, behind: behind(), told: told() + offset }),
        });
        if (plan.adAtLook) { const t = setInterval(() => { if (!played()) return; clearInterval(t); sim.onLook = () => sim.adStarts(); }, 2); }   // between the first look at a playing video and what PiPlay does then
        if (!plan.player || !video) P.remove(); else if (plan.ad) sim.adStarts(); else setTimeout(opens, plan.opens);
        </script>
        """;
}
