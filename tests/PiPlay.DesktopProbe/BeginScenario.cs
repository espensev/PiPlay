using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Models;

/// <summary>
/// A returned position on real pages, while YouTube is still starting the video on a slow line, and through an ad if one comes. The probe
/// only watches: before a video has played nobody may press anything there. The presses are in the scenario `offline-presses`.
/// </summary>
internal static partial class Program
{
    // Where the middle of the bar is and what a press there would hit, every time that changes, from the first moment of the page until the video plays. It presses nothing.
    const string BarWatch = """
        (() => {
          const hits = window.__bar = [], began = performance.now(); let last = null;
          const timer = setInterval(() => {
            FOUND
            const bar = document.querySelector('.ytp-progress-bar'), r = bar && bar.getBoundingClientRect(); if (!v || !r || !r.width) return;
            const x = Math.round(r.left + r.width / 2), y = Math.round(r.top + r.height / 2), e = document.elementFromPoint(x, y), on = e ? (e.id ? '#' + e.id : '') + [...e.classList].slice(0, 2).map(c => '.' + c).join('') || e.tagName : 'nothing';
            const now = `${e && e.closest('.ytp-progress-bar-container') ? 'the bar' : 'NOT the bar'} at ${x},${y}: ${on}${p.matches('.ad-showing,.ad-interrupting') ? ', during an ad' : ''}`;
            if (now !== last) { hits.push(`${Math.round(performance.now() - began)} ms ${last = now}`); if (window.__rec) window.__rec('a press would hit ' + now); }
            if (v.played.length && v.currentTime > 3 || hits.length > 40) clearInterval(timer);
          }, 25);
        })()
        """;

    static async Task BeginScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true; LetItLeave(core);
        await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}"); await core.AddScriptToExecuteOnDocumentCreatedAsync(BarWatch.Replace("FOUND", Found));
        string[] videos = ["9bZkp7q19f0", "kJQP7kiw5Fk", "9bZkp7q19f0", "JGwWNGJdvx8", "9bZkp7q19f0", "OPf0YbXqDm0"]; int waited = 0, ads = 0; var end = Environment.TickCount64 + 170_000;
        for (var i = 0; Environment.TickCount64 < end; i++)
        {
            var id = videos[i % videos.Length]; Case($"{id} from 60 s on a slow line; 200 s and 1.5 times the speed come back at once");
            await core.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions", """{"offline":false,"latency":80,"downloadThroughput":400000,"uploadThroughput":400000}""");
            core.Navigate($"https://www.youtube.com/watch?v={id}&t=60s"); await Until(() => VideoIn(core.Source) == id, 8_000); await Task.Delay(200);
            _ = s_main.ApplyReturnActionAsync(new PlayerReturnState { VideoId = id, LastKnownSeconds = 200, PlaybackRate = 1.5, Paused = false, Muted = false });
            await JsUntil(browser, "(()=>{" + Found + "return !!v&&v.readyState>0})()", 30_000); var began = Ms; await Task.Delay(1500);
            await core.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions", """{"offline":false,"latency":0,"downloadThroughput":-1,"uploadThroughput":-1}""");
            // Four seconds after the start: the moment at which the check of 22 December read the page without asking for an ad.
            await Task.Delay(2500); var then = await Js(browser, "(()=>{" + Found + "return JSON.stringify(v?{at:Math.round(v.currentTime*10)/10,speed:v.playbackRate,ad:p.matches('.ad-showing,.ad-interrupting')}:null)})()");
            var ad = s_seen.FirstOrDefault(x => x.At > s_since && x.State.Contains(" AD")); if (ad is not null) ads++; var late = ad is not null && s_seen.Any(x => x.At > s_since && x.At < ad.At && x.State.Contains($"player {id}") && x.State.Contains("ready ") && !x.State.Contains("ready 0"));
            var played = await JsUntil(browser, "(()=>{" + Found + "return !!v&&!v.paused&&!v.seeking&&v.readyState>2&&v.played.length>0&&!p.matches('.ad-showing,.ad-interrupting')})()", 60_000); if (played) await Task.Delay(1500);
            var what = $"4 s after the start it stood at {JsonSerializer.Deserialize<string>(then)}{(ad is null ? "" : $"; an ad after {ad.At - began} ms{(late ? ", when the video was already there" : "")}")}; a press on the bar would have hit: {string.Join("; ", JsonSerializer.Deserialize<string[]>(JsonSerializer.Deserialize<string>(await Js(browser, "JSON.stringify(window.__bar||[])"))!)!)}";
            if (!played) { NotTested($"{id}: it did not play within a minute", what); continue; }
            var now = await Now(browser); var speed = await Js(browser, "document.querySelector('#movie_player video').playbackRate"); if (s_seen.Any(x => x.At > s_since && x.What.Contains("still wants"))) waited++;
            Check($"{id}{(ad is null ? "" : ", through an ad")}: it goes on at 200, at speed 1.5", now is { Ad: false, Paused: false, At: > 198 } && now.Value.Id == id && VideoIn(core.Source) == id && now.Value.At < 200 + (Ms - began) / 1000.0 * 2 && speed == "1.5", $"{await SayNow(browser)} at speed {speed}; {what}");
        }
        Say($"     the position waited in {waited} loads; an ad came in {ads}"); if (ads == 0) NotTested("a returned position through an ad: none came");
    }
}
