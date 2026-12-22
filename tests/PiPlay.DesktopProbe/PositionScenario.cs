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
    const string PressNext = "const b = document.querySelector('.ytp-next-button'); if (!b) return 'none'; b.click(); return 'pressed';";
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
        await Task.Delay(1800); return true;
    }

    static int? SecondsIn(string? address) => System.Text.RegularExpressions.Regex.Match(address ?? "", @"[?&]t=(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    /// <summary>The time before leaks when another video starts with it. A stream is no such video: what counts there is that it plays the live picture.</summary>
    static async Task CheckStart(string what, WebView2 page, string? address)
    {
        if (await LivePlays(page, 20_000) is { Live: true } s) { await Task.Delay(1500); s = await LiveSoon(page); Check($"{what}: a live stream, at the live picture", s.AtHead == true || s.Behind < 60, $"{address}; {s}"); }
        else Check(what, SecondsIn(address) is null or < 60, address);
    }

    static async Task PositionScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton"); var auto = Named<System.Windows.Controls.Primitives.ToggleButton>("AutoToggle");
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
            Check($"{how} opens another video", p.ReturnVideoId != from, p.ReturnVideoId); var stream = await LiveNow(page) is { Live: true } s ? s : null;
            // The fault: another video, with a time that only the one before it had reached. A stream's own time lies far beyond that.
            var wrong = held.Where(h => h.Video != from && h.Seconds >= 150 && (stream is null || h.Seconds < 260)).Select(h => $"{h.At - pressed} ms: {h.Seconds}").ToList();
            Check($"after {how}, PiPlay never holds the old time for the new video", wrong.Count == 0, string.Join("; ", wrong)); var time = p.ReturnSecondsForTests;
            if (stream is not null)
            {
                bool Near(double? clock) => time is { } t && clock is { } c && Math.Abs(t - c) <= 3; Say("     that is a live stream: " + stream);
                Check($"after {how}, PiPlay holds a time of the stream's", Near(stream.At) || Near(stream.Told), $"{time}, on {(stream.Offset == 0 ? "the one clock there is" : Near(stream.At) ? "the element's clock, which only this page has" : Near(stream.Told) ? "the stream's own clock" : "no clock of it")}"); continue;
            }
            var ad = await Js(page, "!!document.querySelector('#movie_player.ad-showing')") == "true";   // then the video waits at its start
            Check($"after {how}, PiPlay follows the new video's own time", ad ? time is 0 : time is > 0 and < 60, $"{time}{(ad ? ", an ad is showing" : "")}");
        }

        // 2. Pick another video and bring the video back at once, while the player still has the old one.
        if (await At200(page))
        {
            Case("another video, and back at once"); var from = p.ReturnVideoId; var went = await Send(page, Bunny, "a recommendation", PickRecommendation, 5_000); await Until(() => p.ReturnVideoId != from, 2_000); var to = p.ReturnVideoId;
            p.Close(); Check("the Popout closes at once", await Until(() => Player is null, 8_000)); await Task.Delay(300);
            var address = browser.CoreWebView2.Source; if (went is null or "none") NotTested("the main window after a quick return"); else { Check("the main window goes to the new video", address.Contains(to!), address); await CheckStart("and not to the old time", browser, address); }
        }
        watching = false; await watcher; if (Player is not null) { p.Close(); await Until(() => Player is null, 5_000); }

        // 3. In the main window: pick another video and pop it out at once.
        if (await At200(browser))
        {
            Case("another video in the main window, and out at once"); var picked = await Send(browser, Bunny, "a recommendation", PickRecommendation, 5_000); await Until(() => !browser.CoreWebView2.Source.Contains(Bunny), 2_000); Press(popOut);
            if (picked is null or "none") NotTested("a quick pop-out");
            else if (await Until(() => Player is { IsLoaded: true }, 12_000)) { await Mute(); var address = Player!.CurrentLiveUrl; await CheckStart("a quick pop-out starts the new video without the old time", PageOf(Player), address); await FirstPause(VideoIn(address)); }
            else Check("a quick pop-out opens the Popout", false, Dialog()?.Title);
            await Closed();
        }

        // 4. The same by Auto.
        if (await At200(browser))
        {
            await Click(auto); await Until(() => Player is { IsLoaded: true }, 12_000); await Closed();   // it takes the open video first
            await Task.Delay(1500); Case("another video in the main window, and Auto"); var pressed = Ms; var picked = await Send(browser, Bunny, "a recommendation", PickRecommendation, 5_000);
            if (picked is null or "none") NotTested("a pop-out by Auto");
            else if (await Until(() => Player is { IsLoaded: true }, 12_000)) { await Mute(); var address = Player!.CurrentLiveUrl; Say($"     after {Ms - pressed} ms: {address}, picked {picked}"); await CheckStart("Auto starts the new video without the old time", PageOf(Player), address); }
            else Check("Auto opens the Popout", false, Dialog()?.Title);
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
