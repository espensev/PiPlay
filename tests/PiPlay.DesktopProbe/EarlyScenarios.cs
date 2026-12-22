using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Services;

/// <summary>Pop-outs in a page's first moments, which is when Auto acts. The page keeps the record, so nothing falls between two samples.</summary>
internal static partial class Program
{
    const string PageRecorder = """
        (() => {
          if (window.__log) return; const log = window.__log = [];
          const who = v => ((v.closest && v.closest('[id]')) || {}).id || (v.isConnected ? '?' : 'detached');
          const note = (what, v) => log.push([Date.now(), what, who(v), v.paused, v.muted, Math.round(v.currentTime * 100) / 100]);
          for (const e of ['play', 'playing', 'pause', 'volumechange', 'loadstart', 'emptied'])
            document.addEventListener(e, x => { if (x.target instanceof HTMLMediaElement) note(e, x.target); }, true);
          // Every time PiPlay's own scripts look for the video.
          const find = Document.prototype.querySelector;
          Document.prototype.querySelector = function (s) {
            const v = find.call(this, s);
            if (typeof s === 'string' && s.includes('video.html5-main-video')) v ? note('PiPlay looks', v) : log.push([Date.now(), 'PiPlay finds no video', s, null, null, 0]);
            return v;
          };
        })();
        """;

    static async Task<List<JsonElement>> PageLog(WebView2 browser) =>
        [.. JsonDocument.Parse(JsonSerializer.Deserialize<string>(await Js(browser, "JSON.stringify(window.__log||[])")) ?? "[]").RootElement.EnumerateArray()];

    static void SayLog(IEnumerable<JsonElement> log, long zero)
    {
        foreach (var x in log) Say($"     {x[0].GetInt64() - zero,6} ms  {x[1].GetString(),-22} {x[2].GetString(),-14} paused {x[3],-5} muted {x[4],-5} at {x[5]}");
    }

    /// <summary>When the main window as a whole was muted, by PiPlay.</summary>
    static readonly List<(long At, bool On)> s_mutes = [];
    static bool MutedAt(long at) => s_mutes.LastOrDefault(m => m.At <= at).On;
    static long Ms => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    const string AnyVideo = "[...document.querySelectorAll('video')].find(v=>v.readyState>0)";

    /// <summary>What could be heard: a frame has played ("playing"), the video is not muted, and neither is the window.</summary>
    static List<(long From, long To)> Heard(List<JsonElement> log)
    {
        long? since = null; var running = false; var loud = new List<(long From, long To)>();
        foreach (var x in log.Where(x => x[3].ValueKind != JsonValueKind.Null))
        {
            var at = x[0].GetInt64(); running = x[1].GetString() switch { "playing" => true, "emptied" or "loadstart" => false, _ => running && !x[3].GetBoolean() };
            if (running && !x[4].GetBoolean()) since ??= at; else if (since is { } from) { loud.Add((from, at)); since = null; }
        }
        if (since is { } still) loud.Add((still, Ms));
        var heard = new List<(long From, long To)>();
        foreach (var (from, to) in loud) for (var t = from; t < to; t += 5) { if (MutedAt(t)) continue; if (heard.Count > 0 && heard[^1].To == t) heard[^1] = (heard[^1].From, t + 5); else heard.Add((t, t + 5)); }
        return heard;
    }

    /// <summary>Is the Source silent for as long as the Popout has the video, and audible again after every way back?</summary>
    static async Task RaceScenario()
    {
        var browser = Named<WebView2>("Browser"); var button = Named<Button>("PopOutButton"); var auto = Named<ToggleButton>("AutoToggle");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000));
        // From here on only PiPlay mutes the main window. Nothing can be heard: the browser runs without sound.
        var core = browser.CoreWebView2; core.IsMuted = false; core.IsMutedChanged += (_, _) => s_mutes.Add((Ms, core.IsMuted));
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);

        async Task<bool> SoundIsBack(string how)
        {
            var plays = await JsUntil(browser, $"(()=>{{const v={AnyVideo};return !!v&&!v.paused&&!v.muted}})()", 8_000);
            Check($"after {how}, the main window plays with sound", plays && !core.IsMuted, $"window muted {core.IsMuted}, video {await Js(browser, $"(()=>{{const v={AnyVideo};return v?'paused '+v.paused+', muted '+v.muted:'none'}})()")}");
            return plays;
        }

        var restarts = 0; var back = 0;
        foreach (var (page, byAuto) in new[] { ("shorts/3jOPks7goKk", false), ("watch?v=eRsGyueVLvQ", false), ("shorts/3jOPks7goKk", false), ("watch?v=aqz-KE-bpKQ", true), ("watch?v=R6MlUcmOul8", true), ("watch?v=jNQXAC9IVRw", true) })
        {
            // Turning Auto on pops out whatever plays now, so do it on a page without a video.
            if (byAuto && auto.IsChecked != true) { core.Navigate("https://www.youtube.com/feed/history"); await Task.Delay(1500); await Click(auto); }
            var url = "https://www.youtube.com/" + page; core.Navigate(url);
            if (!byAuto)
            {
                for (var i = 0; i < 1500 && await Js(browser, $"location.href.startsWith('{url}')&&(window.__log||[]).some(x=>x[1]==='play')") != "true"; i++) await Task.Delay(8);
                await Click(button);
            }
            var how = $"{(byAuto ? "Auto" : "a quick press")}, {page}";
            if (!await Until(() => Player is { IsLoaded: true }, 12_000)) { Check($"the Popout opens: {how}", false, Dialog()?.Title); SayLog(await PageLog(browser), Ms); Dialog()?.Close(); continue; }
            var opened = Ms; await Mute(); await Task.Delay(4000);
            var log = await PageLog(browser); Say($"  == {how} (0 ms = Popout shown)"); SayLog(log, opened);
            foreach (var m in s_mutes.Where(m => m.At > opened - 3000)) Say($"     {m.At - opened,6} ms  window muted {m.On}");
            var restarted = log.Any(x => x[0].GetInt64() > opened && x[1].GetString() == "playing"); if (restarted) { restarts++; Say("     YouTube started the video again by itself"); }
            var after = Heard(log).Where(h => h.To > opened).Select(h => (From: Math.Max(h.From, opened) - opened, To: h.To - opened)).ToList();
            Check("the main window stays silent once the Popout is shown", after.Count == 0, string.Join(", ", after.Select(h => $"{h.To - h.From} ms of sound from {h.From} ms")));

            // What YouTube does now and then, on purpose: the video starts again, with sound. Never while an ad shows there.
            if (await Js(browser, "!!document.querySelector('.ad-showing,.ad-interrupting')") == "true") { Say("     an ad shows in the main window: not started again"); back++; Player!.Close(); await Until(() => Player is null, 8_000); continue; }
            var from = Ms; await Js(browser, $"(()=>{{const v={AnyVideo};v.muted=false;v.play()}})()");
            var ran = await JsUntil(browser, $"(()=>{{const v={AnyVideo};return !v.paused&&!v.muted}})()", 900); var muted = core.IsMuted;
            var stopped = await JsUntil(browser, $"{AnyVideo}.paused", 2_500);
            Check("a video that starts again there is not heard, and is paused again", ran && muted && stopped && Heard(await PageLog(browser)).All(h => h.To <= from), $"it ran {ran}, window muted {muted}, paused again after {Ms - from} ms");

            var way = back++ % 2 == 0 ? "closing the Popout" : "Bring video back";
            if (way == "closing the Popout") Player!.Close(); else await Click(button);
            await Until(() => Player is null, 8_000); await SoundIsBack(way); await Task.Delay(700);
        }
        Say($"     YouTube started a video again by itself in {restarts} of 6 launches"); if (auto.IsChecked == true) await Click(auto);

        // A page that will not stop its video, for good or for a moment.
        foreach (var (what, ms) in new[] { ("never", int.MaxValue), ("after 350 ms", 350) })
        {
            core.Navigate("https://www.youtube.com/watch?v=aqz-KE-bpKQ"); await Task.Delay(1500); await JsUntil(browser, Plays, 20_000);
            await Js(browser, $"(()=>{{const real=HTMLMediaElement.prototype.pause;let first=0;HTMLMediaElement.prototype.pause=function(){{first=first||performance.now();if(performance.now()-first>{ms})return real.call(this)}}}})()");
            var pressed = Ms; await Click(button); await Until(() => Player is { IsLoaded: true } || Dialog() is not null, 12_000); var took = Ms - pressed;
            var said = File.ReadLines(AppPaths.LogFile).LastOrDefault(l => l.Contains("attempt")) ?? "nothing";
            if (ms > 1000)
            {
                Check("a page that never stops its video ends the launch, after about a second", Dialog() is not null && Player is null && took is > 900 and < 4000, $"{took} ms, dialog {Dialog()?.Title}, log: {said}");
                Check("and the window is no longer muted while the message is up", !core.IsMuted); Dialog()?.Close(); await SoundIsBack("a failed launch");
            }
            else { Check("a page that needs a moment still pops out", Player is not null && Dialog() is null, $"{took} ms, log: {said}"); Dialog()?.Close(); await Mute(); Player?.Close(); await Until(() => Player is null, 8_000); }
        }
    }

    /// <summary>The way PiPlay starts for someone who uses Auto: the last video loads and pops out by itself.</summary>
    static async Task StartScenario()
    {
        var browser = Named<WebView2>("Browser"); var began = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await Until(() => browser.CoreWebView2 is not null, 15_000);
        await Until(() => Player is { IsLoaded: true } || Dialog() is not null, 12_000);
        Check("Auto pops the last video out at start", Player is not null, $"after {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - began} ms; dialog: {Dialog()?.Title ?? "none"}");
        if (Player is not null) Check("at the time that its address names", SecondsIn(Player.CurrentLiveUrl) is >= 60 and < 65, Player.CurrentLiveUrl);
        await Task.Delay(1500); SayLog(await PageLog(browser), began);
        Dialog()?.Close(); if (Player is { } p) { p.Close(); await Until(() => Player is null, 5_000); }
    }
}
