using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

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

    /// <summary>Does the Source stay silent when the Popout opens before the video's first frame?</summary>
    static async Task RaceScenario()
    {
        var browser = Named<WebView2>("Browser"); var button = Named<Button>("PopOutButton"); var auto = Named<ToggleButton>("AutoToggle");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);
        foreach (var (page, byAuto) in new[] { ("shorts/3jOPks7goKk", false), ("watch?v=eRsGyueVLvQ", false), ("shorts/3jOPks7goKk", false), ("watch?v=aqz-KE-bpKQ", true), ("watch?v=R6MlUcmOul8", true), ("watch?v=jNQXAC9IVRw", true) })
        {
            // Turning Auto on pops out whatever plays now, so do it on a page without a video.
            if (byAuto && auto.IsChecked != true) { browser.CoreWebView2.Navigate("https://www.youtube.com/feed/history"); await Task.Delay(1500); await Click(auto); }
            var url = "https://www.youtube.com/" + page; browser.CoreWebView2.Navigate(url);
            if (!byAuto)
            {
                for (var i = 0; i < 1500 && await Js(browser, $"location.href.startsWith('{url}')&&(window.__log||[]).some(x=>x[1]==='play')") != "true"; i++) await Task.Delay(8);
                await Click(button);
            }
            var how = $"{(byAuto ? "Auto" : "a quick press")}, {page}";
            if (!await Until(() => Player is { IsLoaded: true }, 12_000)) { Check($"the Popout opens: {how}", false, Dialog()?.Title); SayLog(await PageLog(browser), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); Dialog()?.Close(); continue; }
            var opened = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); await Mute(); await Task.Delay(4000);
            var log = await PageLog(browser); Say($"  == {how} (0 ms = Popout shown)"); SayLog(log, opened);
            // Sound needs a frame: it runs from "playing", or from unmuting while playing, to the next pause or mute.
            long? since = null; var running = false; var heard = new List<(long From, long To)>();
            foreach (var x in log.Where(x => x[3].ValueKind != JsonValueKind.Null))
            {
                var at = x[0].GetInt64(); running = x[1].GetString() switch { "playing" => true, "emptied" or "loadstart" => false, _ => running && !x[3].GetBoolean() };
                if (running && !x[4].GetBoolean()) since ??= at; else if (since is { } from) { heard.Add((from, at)); since = null; }
            }
            if (since is { } still) heard.Add((still, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            var after = heard.Where(h => h.To > opened).Select(h => (From: Math.Max(h.From, opened) - opened, To: h.To - opened)).ToList();
            Check("the Source stays silent once the Popout is shown", after.Count == 0, string.Join(", ", after.Select(h => $"{h.To - h.From} ms of sound from {h.From} ms")));
            Player!.Close(); await Until(() => Player is null, 8_000); await Task.Delay(700);
        }
    }

    /// <summary>The way PiPlay starts for someone who uses Auto: the last video loads and pops out by itself.</summary>
    static async Task StartScenario()
    {
        var browser = Named<WebView2>("Browser"); var began = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await Until(() => browser.CoreWebView2 is not null, 15_000);
        await Until(() => Player is { IsLoaded: true } || Dialog() is not null, 12_000);
        Check("Auto pops the last video out at start", Player is not null, $"after {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - began} ms; dialog: {Dialog()?.Title ?? "none"}");
        await Task.Delay(1500); SayLog(await PageLog(browser), began);
        Dialog()?.Close(); if (Player is { } p) { p.Close(); await Until(() => Player is null, 5_000); }
    }
}
