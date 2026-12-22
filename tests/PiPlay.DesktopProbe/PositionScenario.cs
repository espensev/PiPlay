using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>Whose time does PiPlay hold when the Popout moves to another video by itself?</summary>
internal static partial class Program
{
    // One line whenever the address, the player's own video, the ad state or the clock's direction changes, or
    // the place that the player tells for the video jumps. During an ad that is not the time of the element.
    const string MoveRecorder = """
        (() => {
          if (window.__moves) return; const log = window.__moves = []; let last = '', at = -1, place = null;
          const look = () => {
            const p = location.pathname.startsWith('/shorts/') && document.querySelector('#shorts-player') || document.querySelector('#movie_player');
            const v = p && p.querySelector('video.html5-main-video') || document.querySelector('video');
            const address = new URLSearchParams(location.search).get('v') || location.pathname;
            let own = '-'; try { own = p.getVideoData().video_id; } catch (e) { own = 'no player api'; }
            const flexy = document.querySelector('ytd-watch-flexy'); const attr = flexy && flexy.getAttribute('video-id') || '-';
            const ad = !!p && (p.classList.contains('ad-showing') || p.classList.contains('ad-interrupting'));
            let told = null; try { told = p.getCurrentTime(); } catch (e) { }
            const t = v ? v.currentTime : -1; const jump = Math.abs(t - at) > 1.5 || Math.abs((told ?? -1) - (place ?? -1)) > 1.5; at = t; place = told;
            const key = [address, own, attr, ad, v && v.paused, v && v.readyState > 0].join('|');
            if (key !== last || jump) { last = key; log.push([Date.now(), address, own, attr, ad, v ? v.paused : null, v ? v.readyState : -1, Math.round(t * 10) / 10, v && Number.isFinite(v.duration) ? Math.round(v.duration) : -1, told === null ? 'unknown' : Math.round(told * 10) / 10]); }
          };
          setInterval(look, 8);
        })()
        """;

    // Moves inside the page, the way a click on YouTube's own links does.
    const string PickRecommendation = "(()=>{const a=[...document.querySelectorAll('#related a[href*=\"/watch?v=\"], ytd-watch-next-secondary-results-renderer a[href*=\"/watch?v=\"]')].find(a=>!a.href.includes('list='));if(!a)return 'none';a.click();return a.href})()";
    const string PressNext = "(()=>{const b=document.querySelector('.ytp-next-button');if(!b)return 'none';b.click();return 'pressed'})()";
    // Not every page links to a Short. YouTube's own router takes the same request without one.
    const string OpenShort = """
        (() => {
          const a = document.querySelector('a[href^="/shorts/"]'); if (a) { a.click(); return a.href; }
          const app = document.querySelector('ytd-app'); if (!app) return 'none';
          const id = '3jOPks7goKk';
          app.dispatchEvent(new CustomEvent('yt-navigate', { bubbles: true, composed: true, detail: { endpoint: {
            commandMetadata: { webCommandMetadata: { url: '/shorts/' + id, webPageType: 'WEB_PAGE_TYPE_SHORTS', rootVe: 37414 } }, reelWatchEndpoint: { videoId: id } } } }));
          return 'asked for /shorts/' + id;
        })()
        """;
    const string Plays = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&!v.paused&&v.currentTime>1})()";
    const string PlaysWithLinks = "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1&&document.querySelectorAll('#related a[href*=\"/watch?v=\"]').length>0})()";

    /// <summary>The ad-free video at 200 s, with its recommendations loaded.</summary>
    static async Task<bool> At200(WebView2 v)
    {
        v.CoreWebView2.Navigate($"https://www.youtube.com/watch?v={Bunny}"); await Task.Delay(1500);
        await JsUntil(v, PlaysWithLinks, 20_000); await Clean(v); await Js(v, MoveRecorder);
        if (!await Seek(v, 200)) return false;
        await Task.Delay(1800); return true;
    }

    static async Task SayMoves(WebView2 v, long zero)
    {
        var moves = JsonDocument.Parse(JsonSerializer.Deserialize<string>(await Js(v, "JSON.stringify((window.__moves||[]).splice(0))"))!).RootElement.EnumerateArray();
        foreach (var x in moves.Where(x => x[0].GetInt64() >= zero - 200)) Say($"     {x[0].GetInt64() - zero,6} ms  address {x[1]}  player {x[2]}  page {x[3]}  ad {x[4]}  paused {x[5]}  ready {x[6]}  t={x[7]} of {x[8]}  told {x[9]}");
    }

    static int? SecondsIn(string? address) => System.Text.RegularExpressions.Regex.Match(address ?? "", @"[?&]t=(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    static async Task PositionScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton"); var auto = Named<System.Windows.Controls.Primitives.ToggleButton>("AutoToggle");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        await JsUntil(browser, Plays, 15_000); await Clean(browser); await Click(popOut);
        Check("the Popout opens", await Until(() => Player is { IsLoaded: true }, 15_000)); if (Player is null) return;
        var p = Player; var page = PageOf(p); await Mute();

        // What PiPlay would bring back, every time it changes.
        var held = new List<(long At, string Line)>(); var watching = true;
        async Task Watch() { var was = ""; while (watching) { var now = $"{p.ReturnVideoId} at {p.ReturnSecondsForTests?.ToString() ?? "unknown"}"; if (now != was) { was = now; held.Add((DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), now)); } await Task.Delay(8); } }
        var watcher = Watch();

        // 1. Every kind of move inside the Popout, from 200 s of the same video, which has no ads.
        foreach (var (how, script) in new[] { ("a recommendation", PickRecommendation), ("the player's Next button", PressNext), ("a Short", OpenShort) })
        {
            if (!await At200(page)) break;
            var from = p.ReturnVideoId; var pressed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); held.Clear();
            Say($"  == {how}: {await Js(page, script)}, from {from} at {p.ReturnSecondsForTests}");
            await Task.Delay(6000); await SayMoves(page, pressed);
            foreach (var h in held) Say($"     {h.At - pressed,6} ms  PiPlay holds {h.Line}");
            Check($"{how} opens another video", p.ReturnVideoId != from, p.ReturnVideoId);
            // The fault: another video, with a time that only the one before it had reached.
            var wrong = held.Where(h => !h.Line.StartsWith(from!) && int.TryParse(h.Line.Split(' ')[^1], out var s) && s >= 150).Select(h => $"{h.At - pressed} ms: {h.Line}").ToList();
            Check($"after {how}, PiPlay never holds the old time for the new video", wrong.Count == 0, string.Join("; ", wrong));
            var ad = await Js(page, "!!document.querySelector('#movie_player.ad-showing')") == "true";   // then the video waits at its start
            Check($"after {how}, PiPlay follows the new video's own time", ad ? p.ReturnSecondsForTests is 0 : p.ReturnSecondsForTests is > 0 and < 60, $"{p.ReturnSecondsForTests}{(ad ? ", an ad is showing" : "")}");
        }

        // 2. Pick another video and bring the video back at once, while the player still has the old one.
        if (await At200(page))
        {
            var from = p.ReturnVideoId; await Js(page, PickRecommendation); await Until(() => p.ReturnVideoId != from, 2_000); var to = p.ReturnVideoId;
            p.Close(); Check("the Popout closes at once", await Until(() => Player is null, 8_000)); await Task.Delay(300);
            var address = browser.CoreWebView2.Source;
            Check("the main window goes to the new video, not to the old time", address.Contains(to!) && SecondsIn(address) is null or < 60, address);
        }
        watching = false; await watcher; if (Player is not null) { p.Close(); await Until(() => Player is null, 5_000); }

        // 3. In the main window: pick another video and pop it out at once.
        if (await At200(browser))
        {
            var picked = await Js(browser, PickRecommendation); await Until(() => !browser.CoreWebView2.Source.Contains(Bunny), 2_000); popOut.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));   // a mouse click takes too long to hit the moment
            if (await Until(() => Player is { IsLoaded: true }, 12_000)) { Check("a quick pop-out starts the new video without the old time", SecondsIn(Player!.CurrentLiveUrl) is null or < 60, $"{Player!.CurrentLiveUrl}, picked {picked}"); await Mute(); await FirstPause(); Player?.Close(); await Until(() => Player is null, 8_000); }
            else Check("a quick pop-out opens the Popout", false, Dialog()?.Title);
        }

        // 4. The same by Auto.
        if (await At200(browser))
        {
            await Click(auto); await Until(() => Player is { IsLoaded: true }, 12_000); Player?.Close(); await Until(() => Player is null, 8_000);   // it takes the open video first
            await Task.Delay(1500); await Js(browser, MoveRecorder); var pressed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); var picked = await Js(browser, PickRecommendation);
            if (await Until(() => Player is { IsLoaded: true }, 12_000)) { Check("Auto starts the new video without the old time", SecondsIn(Player!.CurrentLiveUrl) is null or < 60, $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - pressed} ms: {Player!.CurrentLiveUrl}, picked {picked}"); await Mute(); }
            else Check("Auto opens the Popout", false, Dialog()?.Title);
            await SayMoves(browser, pressed); Player?.Close(); await Until(() => Player is null, 8_000);
        }
    }

    /// <summary>Someone pauses a Popout that came up playing.</summary>
    static async Task FirstPause()
    {
        if (Player is not { } p) return; var page = PageOf(p);
        if (!await JsUntil(page, Plays, 20_000)) { Say("     the Popout did not play, so nothing was paused"); return; }
        await Task.Delay(800); await Js(page, "document.querySelector('#movie_player video').pause()"); await Task.Delay(1500);
        Check("the first pause in the Popout holds", await Js(page, "document.querySelector('#movie_player video').paused") == "true");
    }
}
