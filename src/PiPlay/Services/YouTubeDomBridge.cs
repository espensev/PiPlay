using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace PiPlay.Services;

/// <summary>
/// A snapshot of the YouTube &lt;video&gt; element. Duration is nullable (live/unknown). While an ad shows,
/// time and speed are the video's own where the player tells them, and null where it does not.
/// </summary>
public sealed record PlayerState(
    int? CurrentTime,
    bool Paused,
    int? Duration,
    double? Volume,
    bool? Muted,
    double? PlaybackRate)
{
    // Captured in the same script evaluation as the media state. Never persisted or logged.
    internal string? DocumentUrl { get; init; }

    /// <summary>The video YouTube's player says it has loaded, or null when it does not say.</summary>
    internal string? VideoId { get; init; }

    /// <summary>The player's word for it, unchanged by <see cref="Settle"/>. A write asks for the same again.</summary>
    internal string? InPlayer { get; init; }

    /// <summary>Whether any of it has played yet. A pause after that is somebody's own.</summary>
    internal bool HasPlayed { get; init; }

    /// <summary>The first continuous range played from zero reaches the current picture.</summary>
    internal bool PlayedFromStart { get; init; }

    /// <summary>Whether YouTube has started it. Until then the page still changes time and speed by itself.</summary>
    internal bool IsStarted { get; init; }

    /// <summary>A live stream. One that cannot be rewound has no place.</summary>
    internal bool IsLive { get; init; }

    /// <summary>Known seekable end on the player's clock. Only launch in second zero needs it.</summary>
    internal int? LiveEdge { get; init; }

    /// <summary>Whether someone used YouTube's own controls to move this video, to change its speed, or to
    /// play or pause it, since PiPlay began to listen.</summary>
    internal bool TimePicked { get; init; }
    internal bool SpeedPicked { get; init; }
    internal bool PlayPicked { get; init; }

    /// <summary>A reload can start counting looks from one again during the same wait.</summary>
    internal string? WaitDocument { get; init; }

    /// <summary>The number of this look in its document. A retime rests on the last one.</summary>
    internal int Look { get; init; }

    /// <summary>Whether this look was the first one at its document. What an earlier one told does not
    /// lead up to it.</summary>
    internal bool NewDocument { get; init; }

    /// <summary>
    /// Whether this is a snapshot of that video. YouTube changes its address first and lets the player
    /// go on with the video before, for up to half a second, so the player's word comes before the address.
    /// </summary>
    internal bool IsOf(string? videoId) =>
        (VideoId ?? VideoIn(DocumentUrl)) is not { } own || own == videoId;

    /// <summary>
    /// YouTube Music can name a song differently in the player. Only accept the same pair seen ten
    /// seconds apart in the same document. A player that says nothing cannot establish a pair.
    /// </summary>
    internal PlayerState Settle(string? address, TimeSpan pairedFor) =>
        VideoId is not null && pairedFor >= FollowsWithin && DocumentUrl == address
            && IsMusic(address) && VideoIn(address) is { } named
            ? this with { VideoId = named }
            : this;

    internal static bool IsMusic(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host == "music.youtube.com";

    internal static readonly TimeSpan FollowsWithin = TimeSpan.FromSeconds(10);   // slow lines included

    private static string? VideoIn(string? address) =>
        YouTubeUrlHelper.TryParse(address, out var target) ? target.VideoId : null;
}

/// <summary>
/// What the page says to a write of a returned video's time and speed. Whether they stayed, only the next
/// look tells: an answer says nothing about what YouTube or somebody does a moment later.
/// </summary>
/// <param name="Refused">Why nothing was written, or null. It is still owed then.</param>
/// <param name="Error">What the page threw while it was written.</param>
/// <param name="From">Where the video stood before.</param>
/// <param name="Aim">The place asked for, or the nearest one that the page can play.</param>
/// <param name="FromRate">Its speed before.</param>
/// <param name="WaitForEdge">No time was written while waiting for the live edge to advance.</param>
internal sealed record RetimeResult(
    string? Refused = null, string? Error = null, double? From = null, double? Aim = null, double? FromRate = null,
    bool WaitForEdge = false)
{
    internal static readonly RetimeResult NoAnswer = new("the page did not answer");
}

/// <summary>
/// The ONE place that talks to the YouTube page DOM (spec 12.5, Q-3). All JavaScript is
/// centralized here, uses the resilient selector from spec 26.3, and is best-effort:
/// every call swallows and logs failures so script errors can never crash the app.
/// </summary>
public static class YouTubeDomBridge
{
    internal static readonly TimeSpan ExecutionTimeout = TimeSpan.FromSeconds(5);

    // Resilient video selector (spec 26.3). A Shorts page also holds a hidden #movie_player, so there
    // the Short's own player comes first.
    private const string VideoSelector =
        "(location.pathname.startsWith('/shorts/')&&document.querySelector('#shorts-player video.html5-main-video')" +
        "||document.querySelector('#movie_player video.html5-main-video')" +
        "||document.querySelector('video.html5-main-video')" +
        "||document.querySelector('video'))";

    private const string PlayerSelector = "'#movie_player,.html5-video-player'";

    private const string AskForAd =
        "const player = v.closest(" + PlayerSelector + ");" +
        "const adShowing = !!player && (player.classList.contains('ad-showing') || player.classList.contains('ad-interrupting'));";

    // YouTube starts a video by moving it to its first second itself. Until something has played, the
    // element may still tell zero, and a time set from outside is undone or hangs the video. One that was
    // paused before it played can take a time once it has a picture.
    //
    // The element's clock is not always the video's. An ad plays in the same element on a clock of its own,
    // a zero before the start says nothing, and for a live stream each page counts from its own
    // start: after 13 hours of stream the two are hours apart. The player's clock is the same in every page,
    // and it is the one that a t in the address means. A stream that cannot be rewound has no place at all.
    // While an ad shows nobody can tell: the player's progress is the ad's then, and an ad cannot be rewound.
    private const string AskPlayer = AskForAd +
        "const ask = question => { try { return question(); } catch (e) { return null; } };" +
        "const inPlayer = ask(() => player.getVideoData().video_id) || null, live = ask(() => player.getVideoData().isLive) === true;" +
        "const played = v.played.length > 0, started = played || !live && v.paused && v.readyState > 1;" +
        "const told = live && !adShowing && ask(() => player.getProgressState().allowSeeking) === false ? null" +
        " : played && !adShowing && !live ? v.currentTime" +
        " : adShowing || v.readyState > 0 ? ask(() => player.getCurrentTime()) : null;" +
        "const place = Number.isFinite(told) && (told > 0 || started && !adShowing) ? told : null;";

    internal static readonly string ReadStateScript = $@"
(() => {{
  const v = {VideoSelector};
  if (!v) return null;
  {AskPlayer}
  const edge = live && played && !adShowing && place !== null && place < 1
    ? ask(() => player.getProgressState().seekableEnd) : null;
  return {{
    liveEdge: Number.isFinite(edge) && edge >= 1 ? Math.floor(edge) : null,
    documentUrl: location.href,
    videoId: inPlayer,
    currentTime: place === null ? null : Math.floor(place),
    place,
    paused: !!v.paused,
    hasPlayed: played,
    playedFromStart: played && !live && !adShowing && ask(() =>
      v.played.start(0) < 1 && v.played.end(0) >= v.currentTime - 0.25) === true,
    started,
    isLive: live,
    duration: Number.isFinite(v.duration) ? Math.floor(v.duration) : null,
    volume: Number.isFinite(v.volume) ? v.volume : null,
    muted: typeof v.muted === 'boolean' ? v.muted : null,
    playbackRate: !adShowing && Number.isFinite(v.playbackRate) ? v.playbackRate : null
  }};
}})()";

    /// <summary>
    /// From the first look of a wait on, note when someone uses YouTube's controls:
    /// for the time, the speed, the sound, or to play and pause. Numbers alone cannot tell that from
    /// YouTube's own start. It only listens, and <see cref="BuildEndWaitScript"/> takes it out again.
    /// </summary>
    private static string BuildWaitListener(string wait, string? documentToken = null) => $$"""
  const id = {{JsonSerializer.Serialize(wait)}}, isNew = !window.__piplayWait || window.__piplayWait.id !== id;
  if (isNew) {
    if (window.__piplayWait) window.__piplayWait.end();
    const menu = '.ytp-settings-menu,.ytp-popup', volume = '.ytp-volume-area,.ytp-volume-panel,.ytp-mute-button';
    const bar = '.ytp-progress-bar-container,.ytPlayerProgressBarHost,#progress-bar';
    // A press on the picture or on one of these plays and pauses, and LIVE plays. The player's other controls do not.
    const plays = '.ytp-play-button,.ytp-large-play-button,#play-pause-button';
    const others = 'button,a,.ytp-button,.ytp-chrome-top,.ytp-chrome-bottom,.caption-window,' + bar;
    const live = '.ytp-live-badge';
    let speedAt = -Infinity, menuIsHeld = false;
    const mark = { id, documentToken: {{JsonSerializer.Serialize(documentToken ?? Guid.NewGuid().ToString("N"))}},
      unread: true, looks: 0, time: false, speed: false, sound: false, play: false };
    const adShowing = () => { const v = {{VideoSelector}}; if (!v) return false; {{AskForAd}} return adShowing; };
    const at = (event, places) => !!event.target && !!event.target.closest && !!event.target.closest(places);
    const press = event => {
      if (!event.isTrusted) return;
      // The menu's slider sets the speed for as long as it is held, wherever the pointer is by then.
      if (event.type === 'pointerdown') menuIsHeld = at(event, menu) && !adShowing();
      if ((menuIsHeld || at(event, menu)) && !adShowing()) speedAt = performance.now();
      if (event.type !== 'pointerdown') menuIsHeld = false;
      if (event.button !== 0 || event.type === 'pointercancel' || at(event, menu)) return;
      if (at(event, volume)) { mark.sound = true; return; }
      // During an ad YouTube's bar and keys do not move the video. A link that names a time still does.
      const ad = adShowing();
      if (!ad && (at(event, plays + ',' + live) || at(event, {{PlayerSelector}}) && !at(event, others))) mark.play = true;
      if (event.type !== 'click') {
        if (at(event, bar + ',' + live) && !ad) mark.time = true;
        return;
      }
      const link = at(event, 'a[href]') && event.target.closest('a[href]');
      try {
        const start = link && new URL(link.href, location.href).searchParams;
        if (start && (start.has('t') || start.has('start'))) mark.time = true;
      } catch (e) { /* no address */ }
    };
    // YouTube asks which key it is, not what it writes. That depends on the keyboard.
    const [enter, space, pageUp, end, home, left, up, right, down, J, K, L, M, comma, period] =
      [13, 32, 33, 35, 36, 37, 38, 39, 40, 74, 75, 76, 77, 188, 190];
    const key = event => {
      if (!event.isTrusted || document.hidden) return;   // behind the Popout nobody means this video
      const code = event.keyCode, digit = !event.shiftKey && (code >= 48 && code <= 57 || code >= 96 && code <= 105);
      const moves = code >= pageUp && code <= down, presses = code === space || code === enter;
      if (at(event, menu)) { if (!adShowing()) speedAt = performance.now(); return; }
      if (event.ctrlKey || event.altKey || event.metaKey) return;
      if (at(event, volume) && (moves || presses)) { mark.sound = true; return; }
      if (at(event, 'input,textarea,select,[contenteditable]')) return;
      const inPlayer = at(event, {{PlayerSelector}}), onBar = at(event, bar);
      if (event.shiftKey && (code === comma || code === period) && !adShowing()) speedAt = performance.now();
      else if (code === M || inPlayer && !onBar && (code === up || code === down)) mark.sound = true;
      else if (adShowing()) return;
      else if (presses && at(event, live)) mark.time = mark.play = true;   // YouTube's button plays too
      else if (code === K || code === space && !at(event, 'button,a') || presses && at(event, plays)) mark.play = true;
      else if (digit || [J, L, left, right].includes(code) || onBar && moves || inPlayer && (code === home || code === end)) mark.time = true;
    };
    const speed = event => {
      if ((menuIsHeld || performance.now() - speedAt < 1000) && event.target === {{VideoSelector}} && !adShowing()) mark.speed = true;
    };
    const listen = [['pointerdown', press], ['pointerup', press], ['pointercancel', press], ['click', press], ['keydown', key]];
    for (const [type, listener] of listen) window.addEventListener(type, listener, true);
    document.addEventListener('ratechange', speed, true);
    mark.end = () => {
      for (const [type, listener] of listen) window.removeEventListener(type, listener, true);
      document.removeEventListener('ratechange', speed, true);
      if (window.__piplayWait === mark) window.__piplayWait = undefined;
    };
    window.__piplayWait = mark;
  }
""";

    // ContentLoading starts a new document. Install its listeners immediately, even while an old
    // document's script still holds the gate. Only a regular look may read or write playback state.
    internal static Task ListenOnReloadAsync(CoreWebView2 webView, string wait) =>
        ExecuteRawAsync(webView, $"(() => {{ {BuildWaitListener(wait)} }})()", "listen on reload", documentStart: true);

    internal static string BuildWaitingLookScript(string wait, string? documentToken = null) => $$"""
(() => {
  {{BuildWaitListener(wait, documentToken)}}
  const state = {{ReadStateScript}};
  const mark = window.__piplayWait, newDocument = !!mark.unread;
  mark.unread = !state;
  mark.looks++;
  mark.seen = state && { place: state.place, paused: state.paused, rate: state.playbackRate, at: performance.now() };
  return state && { ...state, timePicked: mark.time, speedPicked: mark.speed, playPicked: mark.play,
    newDocument, waitDocument: mark.documentToken, look: mark.looks };
})()
""";

    internal static string BuildEndWaitScript(string wait) =>
        $"(() => {{ const mark = window.__piplayWait; if (mark && mark.id === {JsonSerializer.Serialize(wait)}) mark.end(); }})()";

    /// <summary>
    /// The one script that writes time and speed, and pauses. Looking and writing are two scripts, and a busy
    /// page can put seconds between them. So this one asks again, in the same breath as it writes: same
    /// document, address and video as in <paramref name="seen"/>, nobody has picked anything, no ad shows
    /// (moving, speeding up or stopping playback touches it), YouTube has started the video, and only playing
    /// has moved it since.
    /// </summary>
    internal static string BuildRetimeScript(
        string wait, PlayerState seen, int? seconds, double? playbackRate, bool pause = false) => $$"""
(() => {
  const v = {{VideoSelector}};
  const refuse = why => ({ refused: why });
  if (!v) return refuse('no video');
  {{AskPlayer}}
  if (!player) return refuse('no player');
  const mark = window.__piplayWait, seconds = {{seconds?.ToString(CultureInfo.InvariantCulture) ?? "null"}}, rate = {{(playbackRate is { } r ? Js(r) : "null")}}, pause = {{(pause ? "true" : "false")}};
  if ({{PageChanged(wait, seen)}} || mark.looks !== {{seen.Look.ToString(CultureInfo.InvariantCulture)}}) return refuse('the page has moved on');
  if (seconds !== null && mark.time || rate !== null && mark.speed || pause && mark.play) return refuse('someone has picked another');
  if (adShowing) return refuse('an ad is showing');
  if (!started) return refuse('the video is still starting');
  if (seconds !== null && live && place === null) return refuse('the stream tells no place');
  // A line of the transcript or a media key moves the video without a press that is known here.
  const canHavePlayed = (performance.now() - mark.seen.at) / 1000 * Math.max(2, v.playbackRate), moved = place - mark.seen.place;
  const jumped = v.paused && mark.seen.paused
    ? Math.floor(place) !== Math.floor(mark.seen.place)
    : moved < -1 || moved > canHavePlayed + 1;
  if (seconds !== null && ((place === null) !== (mark.seen.place === null) || jumped)) return refuse('the video has jumped');
  if (rate !== null && v.playbackRate !== mark.seen.rate) return refuse('the speed has changed');
  // A stream runs on while its page stands still behind the Popout, and the page does not notice. YouTube cuts
  // every jump at the end that the page knows of. There it gets the next piece and learns the new end (measured:
  // after 0.1 s). A page that stands there already learns it by playing on (after 2.5 s).
  const knownEnd = live ? ask(() => player.getProgressState().seekableEnd) : null;
  const goal = seconds !== null && knownEnd > 0 ? Math.min(seconds, knownEnd) : seconds;
  // The first look precedes Play. If still paused on the next one, seek to the old edge to fetch
  // that piece. Waiting for play would leave a paused stream there forever. Speed need not wait.
  const atEdge = seconds !== null && goal < seconds && goal - place < 1;
  const waitForEdge = atEdge && (!v.paused || mark.waitedAt !== knownEnd);
  mark.waitedAt = atEdge ? knownEnd : null;
  const errors = [], reach = v.seekable, last = reach.length - 1, fromRate = v.playbackRate, ahead = live ? place - v.currentTime : 0;
  // The element reaches an hour past the furthest place its page has been. Beyond that only the player gets
  // there, as YouTube's own bar does.
  const far = goal !== null && live && last >= 0 && goal - ahead > reach.end(last) && typeof player.seekTo === 'function';
  const aim = goal === null ? null : far || last < 0 ? goal : Math.min(Math.max(goal, reach.start(0) + ahead), reach.end(last) + ahead);
  if (aim !== null && !waitForEdge) { try { if (far) player.seekTo(aim, true); else v.currentTime = aim - ahead; } catch (e) { errors.push(String(e)); } }
  if (rate !== null) { try { v.playbackRate = rate; } catch (e) { errors.push(String(e)); } }
  if (pause) v.pause();
  return { error: errors.length ? errors.join('; ') : null, from: place, aim, fromRate, waitForEdge };
})()
""";

    // Sound and Play check the user's choices directly. A timer look can change the number between
    // the two calls without changing the document or the video. Only retiming relies on that look's clock.
    private static string PageChanged(string wait, PlayerState seen) => $$"""
!mark || mark.id !== {{JsonSerializer.Serialize(wait)}} || mark.documentToken !== {{JsonSerializer.Serialize(seen.WaitDocument)}} || !mark.seen
    || location.href !== {{JsonSerializer.Serialize(seen.DocumentUrl)}} || !inPlayer || inPlayer !== {{JsonSerializer.Serialize(seen.InPlayer)}}
""";

    private static string GuardReturn((string Wait, PlayerState Seen)? after) => after is { } look
        ? $"{AskPlayer} if ({PageChanged(look.Wait, look.Seen)}) return false;"
        : "";

    private const string CanonicalUrlScript = @"
(() => {
  const link = document.querySelector('link[rel=""canonical""]');
  if (link && link.href) return link.href;
  return location.href;
})()";

    // Header renderers (the Play All button) come before list rows in document order, and
    // querySelectorAll returns document order — so the playlist's own start link wins when present.
    private const string FirstPlaylistItemScript = @"
(() => {
  const links = document.querySelectorAll(
    'ytd-playlist-header-renderer a[href*=""/watch""], ' +
    'yt-page-header-renderer a[href*=""/watch""], ' +
    'ytd-playlist-video-renderer a[href*=""/watch""], ' +
    'yt-lockup-view-model a[href*=""/watch""]');
  for (const a of links) {
    if (a.href) return a.href;
  }
  return null;
})()";

    /// <summary>Keeps the video silent while the Popout is open.</summary>
    internal static readonly string SuppressPlaybackScript = SilenceScript("");

    /// <summary>
    /// Silences the video for the pop-out, and forgets what was pressed before: from here on the silence is
    /// PiPlay's, and so is ending it. Only this one forgets. The other can reach a busy page after the
    /// Popout has closed, and somebody may have pressed something there by then.
    /// </summary>
    internal static readonly string SilenceForPopoutScript =
        SilenceScript("const mark = window.__piplayWait; if (mark) mark.sound = mark.play = false;");

    private static string SilenceScript(string first) => $@"
(() => {{
  const v = {VideoSelector};
  if (!v) return false;
  try {{
    {first}
    v.muted = true;
    v.pause();
    return v.muted === true && v.paused === true;
  }} catch (e) {{
    return false;
  }}
}})()";

    // A success in one operation must not reopen the log gate for an unrelated persistent failure
    // (for example, a healthy 4 Hz player-state read beside a failing 1 Hz Source suppression).
    // Weak keys keep closed/disposed WebViews collectible.
    private static readonly ConditionalWeakTable<CoreWebView2, DomFailureState> FailureStates = new();

    /// <summary>Read current time / paused / duration, or null if no video or the read failed.</summary>
    /// <param name="wait">The wait whose marks the page should keep, see <see cref="BuildWaitingLookScript"/>.</param>
    public static async Task<PlayerState?> ReadPlayerStateAsync(CoreWebView2 webView, string? wait = null)
    {
        var raw = await ExecuteAsync(webView, wait is null ? ReadStateScript : BuildWaitingLookScript(wait), "player-state read");
        return raw is null ? null : ParsePlayerState(raw);
    }

    internal static PlayerState? ParsePlayerState(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            int? currentTime = root.TryGetProperty("currentTime", out var t) && t.ValueKind == JsonValueKind.Number
                ? t.GetInt32()
                : null;
            var paused = root.GetProperty("paused").GetBoolean();
            int? duration = root.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number
                ? d.GetInt32()
                : null;
            double? volume = root.TryGetProperty("volume", out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetDouble()
                : null;
            bool? muted = root.TryGetProperty("muted", out var m) && m.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? m.GetBoolean()
                : null;
            double? playbackRate = root.TryGetProperty("playbackRate", out var r) && r.ValueKind == JsonValueKind.Number
                ? r.GetDouble()
                : null;
            return new PlayerState(currentTime, paused, duration, volume, muted, playbackRate)
            {
                DocumentUrl = root.GetProperty("documentUrl").GetString(),
                VideoId = root.TryGetProperty("videoId", out var id) && id.ValueKind == JsonValueKind.String
                    && YouTubeUrlHelper.IsVideoId(id.GetString())
                    ? id.GetString()
                    : null,
                InPlayer = root.TryGetProperty("videoId", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null,
                HasPlayed = root.GetProperty("hasPlayed").GetBoolean(),
                PlayedFromStart = Says("playedFromStart"),
                IsStarted = root.GetProperty("started").GetBoolean(),
                IsLive = Says("isLive"),
                LiveEdge = root.TryGetProperty("liveEdge", out var edge) && edge.ValueKind == JsonValueKind.Number
                    && edge.TryGetInt32(out var end) && end > 0 ? end : null,
                TimePicked = Says("timePicked"),
                SpeedPicked = Says("speedPicked"),
                PlayPicked = Says("playPicked"),
                NewDocument = Says("newDocument"),
                WaitDocument = root.TryGetProperty("waitDocument", out var token) ? token.GetString() : null,
                Look = root.TryGetProperty("look", out var look) ? look.GetInt32() : 0,
            };
            bool Says(string what) => root.TryGetProperty(what, out var it) && it.GetBoolean();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to parse YouTube player state.", ex);
            return null;
        }
    }

    /// <summary>
    /// Mute and pause Source playback. True means the script found a video and observed both
    /// post-command states; false means no video, script refusal, or host execution failure.
    /// </summary>
    /// <param name="forPopout">The pop-out itself, see <see cref="SilenceForPopoutScript"/>.</param>
    public static Task<bool> SuppressPlaybackAsync(CoreWebView2 webView, bool forPopout = false) =>
        SuppressPlaybackAsync(async script =>
            (await ExecuteRawAsync(webView, script, "source suppression")).Value ?? string.Empty, forPopout: forPopout);

    /// <summary>Injected executor seam for the suppression acknowledgement contract.</summary>
    internal static async Task<bool> SuppressPlaybackAsync(
        Func<string, Task<string>> executeScriptAsync,
        TimeSpan? executionTimeout = null, bool forPopout = false)
    {
        ArgumentNullException.ThrowIfNull(executeScriptAsync);
        var timeout = executionTimeout ?? ExecutionTimeout;
        var expires = DateTimeOffset.UtcNow.Add(timeout).ToUnixTimeMilliseconds();
        try
        {
            // Timing out the host wait cannot cancel JavaScript already queued in WebView2.
            // Reject it on the page before touching playback or clearing any newer input.
            var silence = forPopout ? SilenceForPopoutScript : SuppressPlaybackScript;
            var script = FormattableString.Invariant($"Date.now() < {expires} && {silence}");
            var value = await AsyncOperationDeadline.RunAsync(_ => executeScriptAsync(script), timeout);
            return IsTrue(value);
        }
        catch (TimeoutException)
        {
            // Task.WaitAsync uses TickCount64 (15.625 ms quantum when no 1 ms timer is active) and can wake
            // before wall-clock UtcNow reaches expires; never report expiry while Date.now() < expires holds.
            while (true)
            {
                var remaining = expires - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (remaining <= 0) break;
                await Task.Delay(TimeSpan.FromMilliseconds(remaining));
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>Plays the video, unless a returned one was played or paused by someone meanwhile.</summary>
    /// <param name="unlessPlayed">A new page starts its video itself. If it has played and stands still by
    /// now, somebody paused it.</param>
    /// <returns>True once Play was issued or a user choice or previous playback superseded it.</returns>
    public static async Task<bool> PlayAsync(CoreWebView2 webView, bool unlessPlayed = false, (string Wait, PlayerState Seen)? after = null) =>
        IsTrue(await ExecuteAsync(webView, $$"""
(() => {
  const v = {{VideoSelector}}, mark = window.__piplayWait;
  if (!v) return false;
  {{GuardReturn(after)}}
  if (mark && mark.play{{(unlessPlayed ? " || v.played.length" : "")}}) return true;
  const p = v.play();
  if (p && p.catch) p.catch(() => {});
  return true;
})()
""", "play"));

    /// <summary>Sets a returned video's time and speed and pauses it, if its page is still the one in
    /// <paramref name="seen"/>.</summary>
    internal static async Task<RetimeResult> RetimeAsync(
        CoreWebView2 webView, string wait, PlayerState seen, int? seconds, double? playbackRate, bool pause) =>
        ParseRetimeResult(await ExecuteAsync(webView, BuildRetimeScript(wait, seen, seconds, playbackRate, pause), "retime"));

    internal static RetimeResult ParseRetimeResult(string? raw)
    {
        try
        {
            return raw is null ? RetimeResult.NoAnswer
                : JsonSerializer.Deserialize<RetimeResult>(raw, JsonSerializerOptions.Web) ?? RetimeResult.NoAnswer;
        }
        catch (JsonException ex)
        {
            Log.Error("Failed to parse the answer to a retime.", ex);
            return RetimeResult.NoAnswer;
        }
    }

    internal static Task EndWaitAsync(CoreWebView2 webView, string wait) =>
        ExecuteVoidAsync(webView, BuildEndWaitScript(wait), "end of wait");

    private static string Js(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Give the Source its sound back, unless someone has set it meanwhile. The speed goes with the
    /// position, see <see cref="RetimeAsync"/>.</summary>
    /// <returns>False when the page has no video, or did not answer.</returns>
    public static async Task<bool> ApplySoundAsync(CoreWebView2 webView, double? volume, bool? muted,
        (string Wait, PlayerState Seen)? after = null) =>
        volume is null && muted is null
            || IsTrue(await ExecuteAsync(webView, BuildApplySoundScript(volume, muted, after), "sound apply"));

    internal static string BuildApplySoundScript(double? volume, bool? muted, (string Wait, PlayerState Seen)? after = null)
    {
        var volumeScript = volume is null ? string.Empty : $"v.volume = {Js(Math.Clamp(volume.Value, 0.0, 1.0))};";
        var mutedScript = muted is null ? string.Empty : $"v.muted = {(muted.Value ? "true" : "false")};";
        return $"(() => {{ const v = {VideoSelector}, mark = window.__piplayWait; if (!v) return false; {GuardReturn(after)} if (!mark || !mark.sound) {{ {volumeScript} {mutedScript} }} return true; }})()";
    }

    /// <summary>Read the page's canonical URL (or location.href) for the currently playing item.</summary>
    public static async Task<string?> ReadCanonicalUrlAsync(CoreWebView2 webView)
    {
        var raw = await ExecuteAsync(webView, CanonicalUrlScript, "canonical-url read");
        if (raw is null) return null;
        try { return JsonSerializer.Deserialize<string>(raw); }
        catch { return null; }
    }

    /// <summary>
    /// Read the first playable item's watch link off a playlist browse page (the header's Play All,
    /// else the first list row), or null when nothing playable is rendered. Best-effort (Q-3): the
    /// caller degrades to popping the playlist page itself. The result is a page-provided string —
    /// callers must strictly re-parse it (PopoutTargetResolver.WithFirstPlaylistItem) and never
    /// navigate it raw.
    /// </summary>
    public static async Task<string?> ReadFirstPlaylistItemUrlAsync(CoreWebView2 webView)
    {
        var raw = await ExecuteAsync(webView, FirstPlaylistItemScript, "playlist first-item read");
        if (raw is null) return null;
        try { return JsonSerializer.Deserialize<string>(raw); }
        catch { return null; }
    }

    private const string DragRetireEvent = "piplay-drag-retire";
    private const string FocusedWithdrawEvent = "piplay-focused-withdraw";

    /// <summary>
    /// Build the document-created script used by <see cref="PlayerSurfaceDragBridge"/>. Kept here
    /// with every other YouTube DOM selector (Q-3): the bridge owns WebView lifecycle/security,
    /// while this class remains the one auditable source for page behavior.
    /// </summary>
    internal static string BuildPassiveSurfaceDragScript(
        string nonce,
        double horizontalThresholdDip,
        double verticalThresholdDip)
    {
        var nonceJson = JsonSerializer.Serialize(nonce);
        var horizontal = Math.Max(1.0, horizontalThresholdDip).ToString("R", CultureInfo.InvariantCulture);
        var vertical = Math.Max(1.0, verticalThresholdDip).ToString("R", CultureInfo.InvariantCulture);

        return $$"""
(() => {
  "use strict";
  if (window.top !== window || window.__piplaySurfaceDrag) return;

  const nonce = {{nonceJson}};
  const thresholdX = {{horizontal}};
  const thresholdY = {{vertical}};
  const interactiveSelector = [
    "a", "button", "input", "select", "textarea",
    "[role='button']", "[role='slider']", "[role='menuitem']", "[contenteditable='true']",
    "[data-piplay-no-drag]", ".piplay-focused-overlay",
    ".ytp-progress-bar-container", ".ytp-volume-area",
    ".ytp-subtitles-button", ".ytp-settings-button", ".ytp-fullscreen-button",
    ".ytp-popup", ".ytp-settings-menu", ".ytp-menuitem",
    ".ytp-ce-element", ".ytp-endscreen-content", ".ytp-cards-button", ".ytp-cards-teaser",
    ".ytp-caption-window-container", ".ytp-ad-overlay-container", ".ytp-ad-player-overlay"
  ].join(",");

  let armed = null;
  let suppressClick = false;
  let documentToken = null;

  // A page that does not keep this gets no listeners either.
  const surface = {
    authorizeDocument(nextToken) {
      documentToken = typeof nextToken === "string" && nextToken.length > 0 ? nextToken : null;
      clearGesture();
      clearSuppression();
    }
  };
  window.__piplaySurfaceDrag = surface;
  if (window.__piplaySurfaceDrag !== surface) return;
  // One that lost it and gets it again must not have the older listeners take the gesture.
  window.dispatchEvent(new Event("{{DragRetireEvent}}"));
  window.addEventListener("{{DragRetireEvent}}", () => surface.authorizeDocument(null));

  function pathFor(event) {
    return typeof event.composedPath === "function" ? event.composedPath() : [event.target];
  }

  function isElement(value) {
    return value && value.nodeType === Node.ELEMENT_NODE;
  }

  function isPassivePlayerPixel(event) {
    const path = pathFor(event);
    let insidePlayer = false;
    for (const item of path) {
      if (!isElement(item)) continue;
      if (item.matches && item.matches(interactiveSelector)) return false;
      if (item.id === "movie_player" || (item.classList && item.classList.contains("html5-video-player")))
        insidePlayer = true;
    }
    if (!insidePlayer && event.target && event.target.closest)
      insidePlayer = !!event.target.closest("#movie_player,.html5-video-player");
    return insidePlayer;
  }

  function clearGesture() {
    armed = null;
  }

  function clearSuppression() {
    suppressClick = false;
  }

  window.addEventListener("pointerdown", event => {
    clearSuppression();
    clearGesture();
    if (!documentToken) return;
    if (!event.isTrusted || !event.isPrimary || event.button !== 0) return;
    if (event.pointerType !== "mouse" && event.pointerType !== "pen") return;
    if (document.fullscreenElement || document.pointerLockElement) return;
    if (!isPassivePlayerPixel(event)) return;
    armed = { id: event.pointerId, x: event.clientX, y: event.clientY,
      captureTarget: event.target, posted: false };
  }, true);

  window.addEventListener("pointermove", event => {
    if (!event.isTrusted || !armed || armed.id !== event.pointerId || armed.posted) return;
    if ((event.buttons & 1) !== 1) { clearGesture(); return; }
    const dx = Math.abs(event.clientX - armed.x);
    const dy = Math.abs(event.clientY - armed.y);
    if (dx < thresholdX && dy < thresholdY) return;

    try {
      const target = armed.captureTarget;
      if (target && typeof target.hasPointerCapture === "function" &&
          target.hasPointerCapture(armed.id)) target.releasePointerCapture(armed.id);
    } catch (_) { /* the asynchronous native move command remains the safe fallback */ }
    armed.posted = true;
    suppressClick = true;
    event.preventDefault();
    event.stopImmediatePropagation();
    try {
      const host = window.chrome && window.chrome.webview;
      if (host) host.postMessage(JSON.stringify({
        channel: "piplay.window", v: 1, type: "dragStart", nonce: nonce,
        documentToken: documentToken
      }));
    } catch (_) { /* best-effort: native strip remains the recovery drag path */ }
  }, { capture: true, passive: false });

  window.addEventListener("pointerup", clearGesture, true);
  window.addEventListener("pointercancel", clearGesture, true);
  window.addEventListener("blur", () => { clearGesture(); clearSuppression(); }, true);
  window.addEventListener("click", event => {
    if (!suppressClick) return;
    clearSuppression();
    event.preventDefault();
    event.stopImmediatePropagation();
  }, true);
})();
""";
    }

    /// <summary>Authorize the passive-drag script in the matching completed document.</summary>
    internal static string BuildPassiveSurfaceDocumentTokenScript(string token)
    {
        var tokenJson = JsonSerializer.Serialize(token);
        return $$"""
(() => {
  const documentToken = {{tokenJson}};
  const surface = window.__piplaySurfaceDrag;
  if (!surface || typeof surface.authorizeDocument !== "function") return false;
  surface.authorizeDocument(documentToken);
  return true;
})()
""";
    }

    /// <summary>
    /// Build the optional Focused-presentation script. It keeps the real watch-page video and
    /// native YouTube controls, gives the player the viewport, and adds a pointer-transparent layer
    /// with the video title and PiPlay's window buttons. It never touches playback. Every selector is
    /// best-effort and idempotent (Q-3/Q-5).
    /// </summary>
    internal static string BuildPlayerFirstSurfaceScript(
        string nonce,
        string accentColor,
        bool fadeEnabled,
        int fadeDelayMs,
        bool topmost = false,
        bool maximized = false,
        bool pageSaved = false)
    {
        var nonceJson = JsonSerializer.Serialize(nonce);
        var accentJson = JsonSerializer.Serialize(accentColor);
        var delay = Math.Clamp(fadeDelayMs, 500, 10_000);
        var fade = fadeEnabled ? "true" : "false";

        return $$"""
(() => {
  "use strict";
  if (window.top !== window || window.__piplayFocusedSurface) return;

  const nonce = {{nonceJson}};
  const STYLE_ID = "piplay-focused-surface-style";
  const ROOT_ID = "piplay-focused-overlay";
  const ACTIVE_CLASS = "piplay-focused-active";
  const config = { accent: {{accentJson}}, fadeEnabled: {{fade}}, fadeDelayMs: {{delay}}, topmost: {{(topmost ? "true" : "false")}}, maximized: {{(maximized ? "true" : "false")}}, pageSaved: {{(pageSaved ? "true" : "false")}} };
  let root = null;
  let controls = null;
  let boundPlayer = null;
  let boundMedia = null;
  let titleObserver = null;
  let hideTimer = 0;
  let mutationQueued = false;
  let enabled = false;
  let surfaceActive = null;
  let documentToken = null;
  let lastPointerRevealAt = 0;
  let cameUpAt = -Infinity;

  // YouTube enforces Trusted Types (CSP require-trusted-types-for 'script'): assigning an HTML
  // string to innerHTML throws there. Every overlay node is created with DOM calls instead.
  const SVG_NAMESPACE = "http://www.w3.org/2000/svg";
  const STAR = "M12 3.6l2.6 5.3 5.9.8-4.3 4.1 1 5.8L12 16.9l-5.2 2.7 1-5.8-4.3-4.1 5.9-.8z";
  const icons = {
    save: [["path", { d: STAR }]],
    saved: [["path", { d: STAR, fill: "currentColor" }]],
    settings: [["path", { d: "M18.4,10.3 L20.9,10.4 V13.6 L18.4,13.7 L17.7,15.3 L19.4,17.2 L17.2,19.4 L15.3,17.7 L13.7,18.4 L13.6,20.9 H10.4 L10.3,18.4 L8.7,17.7 L6.8,19.4 L4.6,17.2 L6.3,15.3 L5.6,13.7 L3.1,13.6 V10.4 L5.6,10.3 L6.3,8.7 L4.6,6.8 L6.8,4.6 L8.7,6.3 L10.3,5.6 L10.4,3.1 H13.6 L13.7,5.6 L15.3,6.3 L17.2,4.6 L19.4,6.8 L17.7,8.7 Z M12,9.2 A2.8,2.8 0 1 0 12,14.8 A2.8,2.8 0 1 0 12,9.2 Z" }]],
    standardView: [["path", { d: "M3.5,5 H20.5 V19 H3.5 Z M3.5,9.5 H20.5" }]],
    pin: [["path", { d: "M9 4h6l-1 6 3 3v2H7v-2l3-3zM12 15v5" }]],
    expand: [["path", { d: "M5.5 5.5h13v13h-13z" }]],
    restore: [["path", { d: "M5.5 8.5h10v10h-10zM8.5 8.5v-3h10v10h-3" }]],
    close: [["path", { d: "M6 6l12 12M18 6L6 18" }]]
  };

  function ensureStyle() {
    if (document.getElementById(STYLE_ID) || !document.head) return;
    const style = document.createElement("style");
    style.id = STYLE_ID;
    style.textContent = `
      html.${ACTIVE_CLASS}, html.${ACTIVE_CLASS} body {
        overflow: hidden !important; background: #000 !important;
      }
      html.${ACTIVE_CLASS} #movie_player,
      html.${ACTIVE_CLASS} .html5-video-player {
        position: fixed !important; inset: 0 !important;
        width: 100vw !important; height: 100vh !important;
        min-width: 0 !important; min-height: 0 !important;
        max-width: none !important; max-height: none !important;
        margin: 0 !important; z-index: 2147483000 !important; background: #000 !important;
      }
      html.${ACTIVE_CLASS} #movie_player .html5-video-container {
        position: absolute !important; inset: 0 !important;
        width: 100% !important; height: 100% !important;
      }
      html.${ACTIVE_CLASS} #movie_player video.html5-main-video,
      html.${ACTIVE_CLASS} video.html5-main-video {
        position: absolute !important; inset: 0 !important;
        width: 100% !important; height: 100% !important;
        left: 0 !important; top: 0 !important;
        object-fit: contain !important; background: #000 !important;
      }
      html.${ACTIVE_CLASS} ytd-popup-container,
      html.${ACTIVE_CLASS} tp-yt-iron-overlay-backdrop,
      html.${ACTIVE_CLASS} tp-yt-paper-dialog {
        z-index: 2147483647 !important;
      }
      .piplay-focused-overlay {
        --piplay-accent: ${config.accent};
        position: fixed; inset: 0; z-index: 2147483646;
        color: #fff; font: 600 13px/1.2 "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif;
        pointer-events: none; opacity: 0; transition: opacity 180ms ease;
      }
      .piplay-focused-overlay::before {
        content: ""; position: absolute; top: 0; left: 0; right: 0; height: 64px; pointer-events: none;
        background: linear-gradient(to bottom, rgba(0,0,0,.5), transparent);
      }
      .piplay-focused-overlay.is-visible { opacity: 1; }
      .piplay-focused-top {
        position: absolute; top: 8px; left: 10px; right: 8px; display: flex; align-items: center; gap: 12px;
        pointer-events: none; transition: transform 180ms ease;
      }
      .piplay-focused-overlay:not(.is-visible) .piplay-focused-top { transform: translateY(-8px); }
      .piplay-focused-heading { flex: 1 1 0; min-width: 4px; display: flex; align-items: center; gap: 8px; }
      .piplay-focused-rail { flex: none; width: 4px; height: 16px; border-radius: 2px; background: var(--piplay-accent); }
      .piplay-focused-title {
        min-width: 0; overflow: hidden; white-space: nowrap; text-overflow: ellipsis;
        user-select: none; text-shadow: 0 1px 3px #000;
      }
      .piplay-focused-plate {
        flex: 0 1 auto; min-width: 0; display: flex; padding: 2px; border-radius: 5px;
        background: rgba(11,14,18,.84); border: 1px solid rgba(255,255,255,.1);
      }
      .piplay-focused-button {
        box-sizing: border-box; flex: 0 1 30px; min-width: 0; width: 30px; height: 28px; margin: 0; padding: 0;
        border: 0; border-radius: 3px; background: transparent; color: #fff;
        display: flex; align-items: center; justify-content: center; pointer-events: none; cursor: pointer;
      }
      .piplay-focused-button:hover { background: rgba(255,255,255,.18); }
      .piplay-focused-button:focus-visible { outline: 2px solid #fff; outline-offset: -2px; }
      .piplay-focused-button[aria-pressed="true"] { color: var(--piplay-accent); background: color-mix(in srgb, var(--piplay-accent) 22%, transparent); }
      .piplay-focused-button[aria-pressed="true"]:hover { box-shadow: inset 0 0 0 1px rgba(255,255,255,.55); }
      .piplay-focused-button.is-danger:hover { background: rgba(196,43,28,.95); }
      .piplay-focused-button svg { width: 17px; max-width: 100%; height: 17px; min-width: 0; fill: none; stroke: currentColor; stroke-width: 1.7; stroke-linecap: round; stroke-linejoin: round; }
      .piplay-focused-overlay.is-visible .piplay-focused-plate,
      .piplay-focused-overlay.is-visible .piplay-focused-button { pointer-events: auto; }
      /* This overlay replaces the native strip, so its buttons, Close above all, must stay on screen
         in the smallest Popout. Windows text scaling shrinks the page further: the buttons shrink
         with it, and the title gives up its room first. */
      @media (max-width: 360px) {
        .piplay-focused-title { display: none; }
      }
      @media (max-width: 240px) {
        .piplay-focused-top { left: 6px; right: 4px; gap: 6px; }
        .piplay-focused-plate { padding: 1px; }
      }
      /* A short page (large Windows text in a small Popout): a lower plate keeps clear of YouTube's
         progress bar. */
      @media (max-height: 110px) {
        .piplay-focused-top { top: 2px; }
        .piplay-focused-plate { padding: 1px; }
        .piplay-focused-button { height: 22px; }
      }
      /* Shorter still, that bar lies under the plate. Three narrow buttons leave part of it free:
         Standard view, which has the other three, Pin and Close. */
      @media (max-height: 90px) {
        .piplay-focused-button { flex-basis: 22px; }
        .piplay-focused-button:is([data-action="saveProfile"], [data-action="settings"], [data-action="fullscreenToggle"]) { display: none; }
      }
    `;
    document.head.appendChild(style);
  }

  function node(tag, attributes, ...children) {
    const element = document.createElement(tag);
    for (const name of Object.keys(attributes)) element.setAttribute(name, attributes[name]);
    for (const child of children) element.appendChild(child);
    return element;
  }

  function icon(name) {
    const svg = document.createElementNS(SVG_NAMESPACE, "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    for (const [tag, attributes] of icons[name]) {
      const shape = document.createElementNS(SVG_NAMESPACE, tag);
      for (const key of Object.keys(attributes)) shape.setAttribute(key, attributes[key]);
      svg.appendChild(shape);
    }
    return svg;
  }

  function button(action, label, iconName, extraClass = "") {
    return node("button", {
      type: "button", class: `piplay-focused-button ${extraClass}`.trim(),
      "data-action": action, "data-piplay-no-drag": "true", "aria-label": label, title: label
    }, icon(iconName));
  }

  function buildRoot() {
    return node("div", { id: ROOT_ID, class: "piplay-focused-overlay is-visible", "data-piplay-no-drag": "true" },
      node("div", { class: "piplay-focused-top" },
        node("div", { class: "piplay-focused-heading" },
          node("span", { class: "piplay-focused-rail", "aria-hidden": "true" }),
          node("span", { class: "piplay-focused-title" })),
        node("div", { class: "piplay-focused-plate" },
          button("saveProfile", "Save as profile", "save"),
          button("settings", "PiPlay settings", "settings"),
          button("togglePresentation", "Switch to Standard view", "standardView"),
          button("pinToggle", "Pin popout on top", "pin"),
          button("fullscreenToggle", "Expand or restore popout", "expand"),
          button("close", "Close popout and return video", "close", "is-danger"))));
  }

  function isWatchPage() {
    const host = location.hostname.toLowerCase();
    return (host === "youtube.com" || host.endsWith(".youtube.com")) && location.pathname === "/watch";
  }

  function playerElement() {
    return document.querySelector("#movie_player,.html5-video-player");
  }

  function video() {
    return document.querySelector("#movie_player video.html5-main-video,video.html5-main-video,video");
  }

  function postWindowAction(action, trustedEvent) {
    if (!documentToken) return;
    if (!trustedEvent || !["close", "pinToggle", "fullscreenToggle", "settings", "saveProfile", "togglePresentation"].includes(action)) return;
    try {
      const host = window.chrome && window.chrome.webview;
      if (host) host.postMessage(JSON.stringify({
        channel: "piplay.focused", v: 1, type: "request", nonce: nonce, documentToken: documentToken, action: action
      }));
    } catch (_) { /* native strip remains available */ }
  }

  function postSurfaceState(active) {
    if (!documentToken) return;
    if (surfaceActive === active) return;
    surfaceActive = active;
    try {
      const host = window.chrome && window.chrome.webview;
      if (host) host.postMessage(JSON.stringify({
        channel: "piplay.focused", v: 1, type: "state", nonce: nonce, documentToken: documentToken, active: active
      }));
    } catch (_) { /* native strip remains visible until a positive state reaches the host */ }
  }

  function cacheControls() {
    controls = root ? {
      title: root.querySelector(".piplay-focused-title"),
      save: root.querySelector('[data-action="saveProfile"]'),
      settings: root.querySelector('[data-action="settings"]'),
      view: root.querySelector('[data-action="togglePresentation"]'),
      close: root.querySelector('[data-action="close"]'),
      pin: root.querySelector('[data-action="pinToggle"]'),
      fullscreenToggle: root.querySelector('[data-action="fullscreenToggle"]')
    } : null;
  }

  function setAttribute(element, name, value) {
    const next = String(value);
    if (element && element.getAttribute(name) !== next) element.setAttribute(name, next);
  }

  function setText(element, value) {
    if (element && element.textContent !== value) element.textContent = value;
  }

  function setIcon(element, name) {
    if (!element || element.dataset.piplayIcon === name) return;
    element.replaceChildren(icon(name));
    element.dataset.piplayIcon = name;
  }

  function setAccent() {
    if (root && root.style.getPropertyValue("--piplay-accent") !== config.accent)
      root.style.setProperty("--piplay-accent", config.accent);
  }

  // YouTube renames the document after its in-page navigation, sometimes well after the new video.
  function updateTitle() {
    if (!controls) return;
    // Signed-in pages lead with the unread notification count: "(3) Name - YouTube".
    // The suffix goes first, so a video named "(1)" keeps its name. One whose name starts with a
    // number, "(500) Days of Summer", cannot be told from a count and loses it.
    let text = String(document.title || "").trim()
      .replace(/ - YouTube$/i, "").replace(/^\(\d{1,3}\+?\) /, "").trim();
    if (/^youtube$/i.test(text)) text = "";
    setText(controls.title, text);
  }

  function watchTitle() {
    if (titleObserver || !document.head) return;
    titleObserver = new MutationObserver(updateTitle);
    titleObserver.observe(document.head, { childList: true, subtree: true, characterData: true });
  }

  function bindMedia(nextMedia) {
    if (boundMedia === nextMedia) return;
    if (boundMedia) {
      boundMedia.removeEventListener("play", revealControls);
      boundMedia.removeEventListener("pause", revealControls);
    }
    boundMedia = nextMedia || null;
    if (boundMedia) {
      boundMedia.addEventListener("play", revealControls);
      boundMedia.addEventListener("pause", revealControls);
    }
  }

  function clearHideTimer() {
    if (hideTimer) window.clearTimeout(hideTimer);
    hideTimer = 0;
  }

  function hasInteractiveAttention() {
    if (!root) return false;
    const focused = document.activeElement && root.contains(document.activeElement) &&
      typeof document.activeElement.matches === "function" &&
      document.activeElement.matches(":focus-visible,:active");
    const hovered = root.querySelector(".piplay-focused-plate:hover");
    return !!focused || !!hovered;
  }

  function hideControlsWhenIdle() {
    hideTimer = 0;
    if (!root || root.hidden || !config.fadeEnabled) return;
    if (hasInteractiveAttention()) {
      hideTimer = window.setTimeout(hideControlsWhenIdle, 250);
      return;
    }
    // While a dialog has the keyboard, the button keeps the user's place for their return.
    if (document.hasFocus()) releaseFocus();
    root.classList.remove("is-visible");
  }

  function revealControls() {
    if (!root || root.hidden) return;
    root.classList.add("is-visible");
    clearHideTimer();
    const media = video();
    if (config.fadeEnabled && media)
      hideTimer = window.setTimeout(hideControlsWhenIdle, config.fadeDelayMs);
  }

  function updateControls() {
    if (!root || root.hidden) return;
    if (!controls) cacheControls();
    bindMedia(video());
    updateTitle();
    if (controls.save) {
      const label = config.pageSaved ? "Saved. Edit this profile" : "Save as profile";
      setIcon(controls.save, config.pageSaved ? "saved" : "save");
      setAttribute(controls.save, "aria-label", label);
      if (controls.save.title !== label) controls.save.title = label;
    }
    if (controls.pin) {
      const label = config.topmost ? "Unpin popout from top" : "Pin popout on top";
      setAttribute(controls.pin, "aria-pressed", config.topmost);
      setAttribute(controls.pin, "aria-label", label);
      if (controls.pin.title !== label) controls.pin.title = label;
    }
    if (controls.fullscreenToggle) {
      const isMax = !!config.maximized;
      setIcon(controls.fullscreenToggle, isMax ? "restore" : "expand");
      setAttribute(controls.fullscreenToggle, "aria-pressed", isMax ? "true" : "false");
      const expandTitle = isMax ? "Restore popout" : "Expand popout";
      if (controls.fullscreenToggle.title !== expandTitle) controls.fullscreenToggle.title = expandTitle;
    }
  }

  // These buttons come up where the window's own bar was. The second click of a double click on that bar is
  // not meant for them.
  function isLeftOver(event) {
    return !!event.pointerType && performance.now() - cameUpAt < 600;
  }

  function handleAction(event) {
    if (!event.isTrusted || isLeftOver(event)) return;
    const control = event.target && event.target.closest ? event.target.closest("[data-action]") : null;
    if (!control || !root || !root.contains(control)) return;
    revealControls();
    postWindowAction(control.dataset.action, event.isTrusted);
    if (event.detail && typeof control.blur === "function") control.blur();
    updateControls();
  }

  // YouTube takes Space for play/pause wherever the key lands. On one of these buttons it must press
  // the button, so it stops here; the default action, the click, still happens.
  function keepPressKeys(event) {
    if (event.key === " " || event.key === "Enter") event.stopPropagation();
  }

  // The mouse must not move the keyboard onto a button: pressed and slid off, it gets no click,
  // and the next Space would still press it.
  function keepFocusInPlace(event) {
    event.preventDefault();
  }

  // A hidden button must not keep the keyboard: Enter would still press it.
  function releaseFocus() {
    const focused = document.activeElement;
    if (root && focused && root.contains(focused) && typeof focused.blur === "function") focused.blur();
  }

  function deactivateSurface() {
    document.documentElement.classList.remove(ACTIVE_CLASS);
    releaseFocus();
    if (root) root.hidden = true;
    clearHideTimer();
    if (titleObserver) titleObserver.disconnect();
    titleObserver = null;
    bindMedia(null);
    boundPlayer = null;
    postSurfaceState(false);
  }

  // The window is in Standard view: nothing of the surface stays in the page, whatever state it is in.
  function withdraw() {
    enabled = false;
    try { deactivateSurface(); }
    catch (_) { /* it goes all the same */ }
    for (const id of [ROOT_ID, STYLE_ID]) {
      const left = document.getElementById(id);
      if (left) left.remove();
    }
    root = null;
    controls = null;
    documentToken = null;
  }

  // YouTube's page may refuse a part of this. Half a surface must not replace the native strip.
  function install() {
    mutationQueued = false;
    if (!enabled) return;
    try { show(); }
    catch (_) { deactivateSurface(); }
  }

  function show() {
    if (!document.documentElement || !document.body) return;
    ensureStyle();
    const player = playerElement();
    if (!isWatchPage() || !player) {
      deactivateSurface();
      return;
    }

    const becameActive = !document.documentElement.classList.contains(ACTIVE_CLASS);
    document.documentElement.classList.add(ACTIVE_CLASS);
    boundPlayer = player;
    let created = false;
    if (!hasControls()) {
      // The page can empty the overlay or replace a single button while leaving the root in place.
      const leftover = document.getElementById(ROOT_ID);
      if (leftover) leftover.remove();
      root = buildRoot();
      document.body.appendChild(root);
      cacheControls();
      root.addEventListener("mousedown", keepFocusInPlace);
      root.addEventListener("click", handleAction);
      root.addEventListener("focusin", revealControls);
      root.addEventListener("keydown", keepPressKeys);
      root.addEventListener("keyup", keepPressKeys);
      created = true;
    }
    const wasHidden = root.hidden;
    root.hidden = false;
    setAccent();
    if (becameActive || created || wasHidden) {
      cameUpAt = performance.now();
      revealControls();
    }
    watchTitle();
    updateControls();
    if (isWhole()) postSurfaceState(true);
    else deactivateSurface();
  }

  function hasControls() {
    return !!root && root.isConnected && !!controls &&
      Object.values(controls).every(control => control && root.contains(control));
  }

  function isWhole() {
    return isWatchPage() && hasControls() && !root.hidden &&
      document.documentElement.classList.contains(ACTIVE_CLASS) && !!document.getElementById(STYLE_ID);
  }

  function queueInstall() {
    if (!enabled || mutationQueued) return;
    mutationQueued = true;
    window.setTimeout(install, 0);
  }

  function revealControlsFromPointer(event) {
    if (surfaceActive !== true || !root || root.hidden || !event.isTrusted) return;
    const now = performance.now();
    if (now - lastPointerRevealAt < 125) return;
    lastPointerRevealAt = now;
    revealControls();
  }

  function revealControlsFromInput(event) {
    if (surfaceActive === true && root && !root.hidden && event.isTrusted) revealControls();
  }

  // A page that does not keep this gets no listeners either.
  const surface = {
    authorizeDocument(nextToken) {
      documentToken = typeof nextToken === "string" && nextToken.length > 0 ? nextToken : null;
      surfaceActive = null;
    },
    reportState() {
      postSurfaceState(isWhole());
    },
    // A state message is lost when YouTube changes the address at that moment, so the host also asks.
    isShown(token) {
      if (!enabled || !documentToken || token !== documentToken) return false;
      if (!isWhole()) install();
      return isWhole();
    },
    activate() {
      enabled = true;
      install();
    },
    configure(next) {
      const before = { ...config };
      if (next && typeof next.accent === "string") config.accent = next.accent;
      if (next && typeof next.fadeEnabled === "boolean") config.fadeEnabled = next.fadeEnabled;
      if (next && Number.isFinite(next.fadeDelayMs)) config.fadeDelayMs = Math.max(500, Math.min(10000, next.fadeDelayMs));
      if (next && typeof next.topmost === "boolean") config.topmost = next.topmost;
      if (next && typeof next.maximized === "boolean") config.maximized = next.maximized;
      if (next && typeof next.pageSaved === "boolean") config.pageSaved = next.pageSaved;
      setAccent();
      // The saved flag follows the page by itself, which is no reason to bring the controls up.
      if (Object.keys(config).some(key => key !== "pageSaved" && config[key] !== before[key])) revealControls();
      updateControls();
    }
  };
  window.__piplayFocusedSurface = surface;
  if (window.__piplayFocusedSurface !== surface) return;
  // Not a part of the above: a page that loses it can still be told to take everything away.
  window.addEventListener("{{FocusedWithdrawEvent}}", withdraw);

  document.addEventListener("pointermove", revealControlsFromPointer, true);
  document.addEventListener("pointerdown", revealControlsFromInput, true);
  document.addEventListener("keydown", revealControlsFromInput, true);
  window.addEventListener("yt-navigate-finish", queueInstall);
  new MutationObserver(mutations => {
    // Title and icon updates leave our controls intact. Rebuild if the page took any away.
    if (root && mutations.every(mutation => root.contains(mutation.target))) {
      if (surfaceActive === true && !hasControls()) queueInstall();
      return;
    }
    if (surfaceActive === true) {
      if (!isWatchPage() || !root || !root.isConnected || !boundPlayer || !boundPlayer.isConnected ||
          !boundMedia || !boundMedia.isConnected) queueInstall();
      return;
    }
    if (isWatchPage()) queueInstall();
  }).observe(document.documentElement || document, { childList: true, subtree: true });

  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", install, { once: true });
  else install();
})();
""";
    }

    /// <summary>Authorize the Focused script in the matching completed document.</summary>
    internal static string BuildPlayerFirstDocumentTokenScript(string token)
    {
        var tokenJson = JsonSerializer.Serialize(token);
        return $$"""
(() => {
  const documentToken = {{tokenJson}};
  const surface = window.__piplayFocusedSurface;
  if (!surface || typeof surface.authorizeDocument !== "function") return false;
  surface.authorizeDocument(documentToken);
  return true;
})()
""";
    }

    /// <summary>Ask an authorized Focused script to repeat its current recovery-chrome state.</summary>
    internal static string BuildPlayerFirstStateRequestScript() =>
        """
(() => {
  const surface = window.__piplayFocusedSurface;
  if (!surface || typeof surface.reportState !== "function") return false;
  surface.activate();
  surface.reportState();
  return true;
})()
""";

    /// <summary>Ask whether the Focused surface is still whole in the document that holds this token.</summary>
    internal static string BuildPlayerFirstShownScript(string token)
    {
        var tokenJson = JsonSerializer.Serialize(token);
        return $$"""
(() => {
  const surface = window.__piplayFocusedSurface;
  return !!surface && typeof surface.isShown === "function" && surface.isShown({{tokenJson}}) === true;
})()
""";
    }

    /// <summary>
    /// Withdraw the Focused surface from an already-loaded watch document: for Standard view, and for a
    /// Focused view that did not open. Returns whether the page is free of it.
    /// </summary>
    internal static string BuildDeactivatePlayerFirstSurfaceScript() =>
        $$"""
(() => {
  window.dispatchEvent(new Event("{{FocusedWithdrawEvent}}"));
  return !document.getElementById("piplay-focused-overlay");
})()
""";

    /// <summary>Build the small live-update command consumed by an installed Focused surface.</summary>
    internal static string BuildPlayerFirstConfigurationScript(
        string accentColor,
        bool fadeEnabled,
        int fadeDelayMs,
        bool topmost,
        bool maximized,
        bool pageSaved)
    {
        var accentJson = JsonSerializer.Serialize(accentColor);
        var delay = Math.Clamp(fadeDelayMs, 500, 10_000);
        var fade = fadeEnabled ? "true" : "false";
        var pin = topmost ? "true" : "false";
        var max = maximized ? "true" : "false";
        var saved = pageSaved ? "true" : "false";
        return $$"""
(() => {
  const surface = window.__piplayFocusedSurface;
  if (surface && typeof surface.configure === "function")
    surface.configure({ accent: {{accentJson}}, fadeEnabled: {{fade}}, fadeDelayMs: {{delay}}, topmost: {{pin}}, maximized: {{max}}, pageSaved: {{saved}} });
})()
""";
    }

    private static async Task<string?> ExecuteAsync(CoreWebView2 webView, string script, string operation)
    {
        var result = await ExecuteRawAsync(webView, script, operation);
        // WebView2 returns the literal "null" for undefined / thrown / null results.
        if (!result.Succeeded || string.IsNullOrEmpty(result.Value) || result.Value == "null") return null;
        return result.Value;
    }

    private static async Task ExecuteVoidAsync(CoreWebView2 webView, string script, string operation)
    {
        _ = await ExecuteRawAsync(webView, script, operation);
    }

    private static async Task<DomExecutionResult> ExecuteRawAsync(
        CoreWebView2 webView,
        string script,
        string operation,
        bool documentStart = false)
    {
        var failureState = FailureStates.GetOrCreateValue(webView);
        try
        {
            var value = documentStart
                ? await AsyncOperationDeadline.RunAsync(_ => webView.ExecuteScriptAsync(script), ExecutionTimeout)
                : await AsyncOperationDeadline.RunSingleFlightAsync(
                    failureState.ExecutionGate, () => webView.ExecuteScriptAsync(script), ExecutionTimeout);
            var suppressed = failureState.GateFor(operation).RecordSuccess();
            if (suppressed is int repeatCount)
                Log.Info($"YouTube DOM {operation} recovered; {repeatCount} repeated failure(s) were suppressed.");
            return new DomExecutionResult(true, value);
        }
        catch (Exception ex)
        {
            if (failureState.GateFor(operation).RecordFailure())
                Log.Error($"YouTube DOM {operation} failed; repeated failures are suppressed until recovery.", ex);
            return new DomExecutionResult(false, null);
        }
    }

    private static bool IsTrue(string? value) =>
        string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private readonly record struct DomExecutionResult(bool Succeeded, string? Value);

    private sealed class DomFailureState
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, ConsecutiveFailureGate> _gates =
            new(StringComparer.Ordinal);

        public SemaphoreSlim ExecutionGate { get; } = new(1, 1);

        public ConsecutiveFailureGate GateFor(string operation)
        {
            lock (_sync)
            {
                if (!_gates.TryGetValue(operation, out var gate))
                {
                    gate = new ConsecutiveFailureGate();
                    _gates.Add(operation, gate);
                }
                return gate;
            }
        }
    }
}
