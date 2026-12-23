using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>Whose time does PiPlay hold when the Popout moves to another video by itself?</summary>
internal static partial class Program
{
    // Moves inside the page, the way a click on YouTube's own links does. The first recommendation that is no stream: a stream has a clock of its own.
    const string PickRecommendation = """
        const a = [...document.querySelectorAll('#related a[href*="/watch?v="], ytd-watch-next-secondary-results-renderer a[href*="/watch?v="]')].find(a => !a.href.includes('list=')
          && !/\b(live|watching)\b/i.test((a.closest('yt-lockup-view-model,ytd-compact-video-renderer') || a).textContent)); if (!a) return 'none'; a.click(); return a.href;
        """;
    const string PressNext = "const b = p.querySelector('.ytp-next-button'); if (!b || !b.getClientRects().length || b.disabled) return 'none'; b.click(); return 'pressed';";
    // Not every page links to a Short. YouTube's own router takes the same request without one.
    const string OpenShort = """
        const a = document.querySelector('a[href^="/shorts/"]'); if (a) { a.click(); return a.href; }
        const app = document.querySelector('ytd-app'); if (!app) return 'none';
        const short = '3jOPks7goKk';
        app.dispatchEvent(new CustomEvent('yt-navigate', { bubbles: true, composed: true, detail: { endpoint: {
          commandMetadata: { webCommandMetadata: { url: '/shorts/' + short, webPageType: 'WEB_PAGE_TYPE_SHORTS', rootVe: 37414 } }, reelWatchEndpoint: { videoId: short } } } }));
        return 'asked for /shorts/' + short;
        """;
    const string Plays = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&!v.paused&&v.currentTime>1})()";
    const string PlaysWithLinks = "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1&&document.querySelectorAll('#related a[href*=\"/watch?v=\"]').length>0})()";

    /// <summary>The ad-free video at 200 s, with its recommendations loaded.</summary>
    static async Task<bool> At200(WebView2 v)
    {
        v.CoreWebView2.Navigate($"https://www.youtube.com/watch?v={Bunny}"); await Task.Delay(1500);
        await JsUntil(v, PlaysWithLinks, 20_000); await Clean(v);
        if (!await Seek(v, Bunny, 200)) { NotTested("what follows from 200 seconds of the first video"); return false; }
        await Task.Delay(1800);
        var start = await LiveNow(v);
        if (start is { Vod: true, Plays: true, At: >= 199 and < 210 } && start.Id == Bunny && start.DocumentId == Bunny) return true;
        NotTested("unconfirmed starting point at 200 s", start);
        return false;
    }

    static int? SecondsIn(string? address) => System.Text.RegularExpressions.Regex.Match(address ?? "", @"[?&]t=(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    /// <summary>The time before leaks when another video starts with it. A stream is no such video: what counts there is that it plays the live picture.</summary>
    static async Task CheckStart(string what, WebView2 page, string? address, string picked)
    {
        var expected = VideoIn(picked);
        if (expected.Length == 0 || expected == Bunny) { NotTested(what, "no different target"); return; }
        Check($"{what}: opened the chosen address", VideoIn(address) == expected, $"{picked} -> {address}");
        if (await LivePlays(page, 20_000) is null) { NotTested(what, "playback did not start"); return; }
        await Task.Delay(1500);
        if (await LiveNow(page) is not { Plays: true } now) { NotTested(what, "playback unsettled"); return; }
        Check($"{what}: the intended player", now.Id == expected && VideoIn(page.CoreWebView2.Source) == expected, now);
        if (!now.Live && !now.Vod) { NotTested(what, "unknown timeline"); return; }
        if (now.Live)
            Check($"{what}: a live stream, at the live picture", now.AtHead == true || now.Head - now.Told is >= -2 and < 15, now);
        else
            Check(what, SecondsIn(address) is null or < 60 && now.At is >= 0 and < 60, $"{address}; {now}");
    }

    static async Task PositionScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        await JsUntil(browser, Plays, 15_000); await Clean(browser); await Click(popOut);
        Check("the Popout opens", await Until(() => Player is { IsLoaded: true }, 15_000)); if (Player is null) return;
        var p = Player; var page = PageOf(p); await Mute();

        // What PiPlay would bring back, every time it changes.
        var held = new List<(long At, string? Video, int? Seconds)>(); var watching = true;
        async Task Watch() { var was = ("", (int?)-1); while (watching) { var now = (p.ReturnVideoId ?? "", p.ReturnSecondsForTests); if (now != was) { was = now; held.Add((Ms, now.Item1, now.Item2)); Note($"PiPlay would bring back {now.Item1} at {now.Item2?.ToString() ?? "an unknown time"}"); } await Task.Delay(8); } }
        var watcher = Watch();

        // 1. Every kind of move inside the Popout, from 200 s of the same video, which has no ads.
        foreach (var (how, act) in new[] { ("a recommendation", PickRecommendation), ("the player's Next button", PressNext), ("a Short", OpenShort) })
        {
            if (!await At200(page)) break;
            Case(how); held.Clear(); var from = p.ReturnVideoId; var pressed = Ms;
            if (await Send(page, Bunny, how, act, 5_000) is not ({ } went and not "none")) { NotTested($"the time after {how}", "nothing was pressed"); continue; }
            Say($"     {went}, from {from} at {p.ReturnSecondsForTests}"); await Task.Delay(6000); SayRecord(pressed);
            var observed = await LiveNow(page);
            var chosen = how == "a recommendation" ? VideoIn(went) : VideoIn(page.CoreWebView2.Source);
            Check($"{how} opens another video", chosen.Length > 0 && chosen != from && p.ReturnVideoId == chosen, p.ReturnVideoId);
            if (observed is null || observed.Id != chosen || observed.DocumentId != chosen || !(observed.Live || observed.Vod))
            { NotTested(how, $"no settled target timeline, {observed}"); continue; }
            var stream = observed.Live ? observed : null;
            // A young stream can itself be near 200. Compare its six seconds of samples to its own clock.
            if (stream is not null && (!stream.Plays || stream.MaySeek is null || stream.MaySeek == true && stream.Told is null))
            { NotTested(how, stream); continue; }
            var wrong = held.Where(h => h.Video == chosen && h.Seconds is { } seconds &&
                (stream is null ? seconds >= 150 : stream.MaySeek == false || Math.Abs(seconds - stream.Told!.Value) > 10))
                .Select(h => $"{h.At - pressed} ms: {h.Seconds}").ToList();
            Check($"after {how}, PiPlay never holds the old time for the new video", wrong.Count == 0, string.Join("; ", wrong)); var time = p.ReturnSecondsForTests;
            if (stream is not null)
            {
                Check($"after {how}, PiPlay uses the stream's own clock",
                    stream.Id == chosen && (stream.MaySeek == false ? time is null :
                    time is { } t && stream.Told is { } clock && Math.Abs(t - clock) <= 3),
                    $"held {time}, stream {stream}"); continue;
            }
            if (!observed.Plays) { NotTested(how, observed); continue; }
            Check($"after {how}, PiPlay follows the new video's own time", time is > 0 and < 60 && observed.At is >= 0 and < 60,
                $"held {time}, {observed}");
        }

        // 2. Pick another video and bring the video back at once, while the player still has the old one.
        if (await At200(page))
        {
            Case("another video, and back at once"); var from = p.ReturnVideoId; var went = await Send(page, Bunny, "a recommendation", PickRecommendation, 5_000); await Until(() => p.ReturnVideoId != from, 2_000); var to = p.ReturnVideoId;
            p.Close(); Check("the Popout closes at once", await Until(() => Player is null, 8_000)); await Task.Delay(300);
            var address = browser.CoreWebView2.Source; if (went is null or "none") NotTested("the main window after a quick return"); else { Check("the main window goes to the new video", address.Contains(to!), address); await CheckStart("and not to the old time", browser, address, went); }
        }
        watching = false; await watcher; if (Player is not null) { p.Close(); await Until(() => Player is null, 5_000); }

        // 3. In the main window: pick another video and pop it out at once.
        if (await At200(browser))
        {
            Case("another video in the main window, and out at once"); var picked = await Send(browser, Bunny, "a recommendation", PickRecommendation, 5_000); await Until(() => !browser.CoreWebView2.Source.Contains(Bunny), 2_000); Press(popOut);
            if (picked is null or "none") NotTested("a quick pop-out");
            else if (await Until(() => Player is { IsLoaded: true }, 12_000)) { await Mute(); var address = Player!.CurrentLiveUrl; await CheckStart("a quick pop-out starts the new video without the old time", PageOf(Player), address, picked); await FirstPause(VideoIn(address)); }
            else Check("a quick pop-out opens the Popout", false, WhyNoPopout());
            await Closed();
        }

        // 4. The same by Auto.
        if (await At200(browser))
        {
            await SetAuto(true); await Until(() => Player is { IsLoaded: true }, 12_000); await Closed();   // it takes the open video first
            await Task.Delay(1500); Case("another video in the main window, and Auto"); var pressed = Ms; var picked = await Send(browser, Bunny, "a recommendation", PickRecommendation, 5_000);
            if (picked is null or "none") NotTested("a pop-out by Auto");
            else if (await Until(() => Player is { IsLoaded: true }, 12_000)) { await Mute(); var address = Player!.CurrentLiveUrl; Say($"     after {Ms - pressed} ms: {address}, picked {picked}"); await CheckStart("Auto starts the new video without the old time", PageOf(Player), address, picked); }
            else Check("Auto opens the Popout", false, WhyNoPopout());
            SayRecord(pressed, 30); await Closed();
        }
    }

    /// <summary>Someone pauses a Popout that came up playing.</summary>
    static async Task FirstPause(string video)
    {
        if (Player is not { } p) return; var page = PageOf(p); await JsUntil(page, Plays, 20_000); await Task.Delay(800);
        if (!await Pause(page, video, 10_000)) { NotTested("the first pause in the Popout holds"); return; }
        await Task.Delay(1500); Check("the first pause in the Popout holds", await Js(page, "document.querySelector('#movie_player video').paused") == "true");
    }
}
