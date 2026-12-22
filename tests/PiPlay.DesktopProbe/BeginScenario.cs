using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Services;

/// <summary>PiPlay's own page scripts in the first moments of a video, while YouTube moves it to its start.</summary>
internal static partial class Program
{
    // Reads the time and tries to set 90 every millisecond, from the first moment of the page on.
    const string FromTheFirstMoment = """
        (() => {
          if (window.__begin) return;
          const it = window.__begin = { read: [], ad: false, taken: '', later: null }, again = new MessageChannel();
          const look = () => {
            const p = document.querySelector('#movie_player'), v = p && p.querySelector('video');
            if (v) {
              it.ad = it.ad || p.classList.contains('ad-showing');
              const state = READ, at = state && state.currentTime;
              if (at !== null && !it.read.includes(at)) it.read.push(at);
              if (state && !(RETIME).refused) {
                it.taken = `ready ${v.readyState}, played ${v.played.length}, state ${p.getPlayerState()}`;
                setTimeout(() => { it.later = { at: v.currentTime, told: p.getCurrentTime(), plays: !v.paused && !v.seeking && v.readyState > 2 }; }, 2500);
                return;
              }
            }
            setTimeout(() => again.port2.postMessage(0), 1);
          };
          again.port1.onmessage = look; look();
        })()
        """;

    /// <summary>
    /// A position of 200 seconds waits in the main window while YouTube starts the video at 60 on a slow
    /// line. Someone presses the bar or a key, or pauses, before anything has played.
    /// </summary>
    static async Task InTheFirstMoment(WebView2 browser, Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        const string starting = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&!!p.getDuration&&p.getDuration()>0&&v.readyState>0&&v.played.length===0&&!p.classList.contains('ad-showing')&&!!document.querySelector('.ytp-progress-bar').getBoundingClientRect().width})()";
        var restore = typeof(PiPlay.MainWindow).GetMethod("RestoreSourceAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
        foreach (var what in new[] { "nothing", "the bar", "a key", "a pause", "the bar", "a key" })
        {
            var id = Random.Shared.Next(2) == 0 ? "kJQP7kiw5Fk" : "9bZkp7q19f0";
            await core.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions", """{"offline":false,"latency":80,"downloadThroughput":400000,"uploadThroughput":400000}""");
            core.Navigate($"https://www.youtube.com/watch?v={id}&t=60s"); await Until(() => VideoIn(core.Source) == id, 5_000);
            _ = (Task)restore.Invoke(s_main, [core, id, 200, 1.5, null])!;
            if (!await JsUntil(browser, starting, 30_000)) { Say($"NOT TESTED  {what}: the start was over, or an ad came   [{await SayNow(browser)}]"); continue; }
            var before = await SayNow(browser); double? picked = null;
            if (what == "the bar")
            {
                using var at = JsonDocument.Parse(JsonSerializer.Deserialize<string>(await Js(browser, "(()=>{const r=document.querySelector('.ytp-progress-bar').getBoundingClientRect();return JSON.stringify({x:Math.round(r.left+r.width/2),y:Math.round(r.top+r.height/2),half:document.querySelector('#movie_player').getDuration()/2})})()"))!);
                var place = $"\"x\":{at.RootElement.GetProperty("x")},\"y\":{at.RootElement.GetProperty("y")}"; picked = at.RootElement.GetProperty("half").GetDouble();
                foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" }) await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", $"{{\"type\":\"{type}\",{place},\"button\":\"{(type == "mouseMoved" ? "none" : "left")}\",\"clickCount\":1}}");
            }
            else if (what == "a key")
            {
                picked = double.Parse(await Js(browser, "document.querySelector('#movie_player').getDuration()/2"), System.Globalization.CultureInfo.InvariantCulture);
                foreach (var type in new[] { "keyDown", "keyUp" }) await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", $"{{\"type\":\"{type}\",\"key\":\"5\",\"code\":\"Digit5\",\"text\":\"5\",\"windowsVirtualKeyCode\":53}}");
            }
            else if (what == "a pause") await Js(browser, "document.querySelector('#movie_player video').pause()");
            var after = await SayNow(browser);
            await core.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions", """{"offline":false,"latency":0,"downloadThroughput":-1,"uploadThroughput":-1}""");
            await Task.Delay(4000); if (what == "a pause") { await Js(browser, "document.querySelector('#movie_player video').play()"); await Task.Delay(1500); }
            var v = await Js(browser, "(()=>{const v=document.querySelector('#movie_player video');return JSON.stringify({at:v.currentTime,rate:v.playbackRate,plays:!v.paused&&v.readyState>2})})()"); using var now = JsonDocument.Parse(JsonSerializer.Deserialize<string>(v)!);
            var stands = now.RootElement.GetProperty("at").GetDouble(); var wanted = picked ?? 200;
            Check($"before anything has played, {what}: the video goes on at {wanted:0}", stands >= wanted - 3 && stands < wanted + 16 && now.RootElement.GetProperty("plays").GetBoolean() && now.RootElement.GetProperty("rate").GetDouble() == 1.5, $"before {before}; after {after}; then {v}");
        }
    }

    static async Task BeginScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        core.Settings.AreDefaultScriptDialogsEnabled = false; core.ScriptDialogOpening += (_, e) => e.Accept();   // YouTube Music asks before it is left
        await InTheFirstMoment(browser, core);
        // The write asks for the page and the video that the look saw. Here both are in one script.
        var write = YouTubeDomBridge.BuildRetimeScript("begin", new PlayerState(0, false, null, null, null, null) { DocumentUrl = "SEEN", InPlayer = "HELD" }, 90, 1)
            .Replace("\"SEEN\"", "state.documentUrl").Replace("\"HELD\"", "state.videoId");
        await core.AddScriptToExecuteOnDocumentCreatedAsync(FromTheFirstMoment.Replace("READ", YouTubeDomBridge.BuildWaitingLookScript("begin").Trim()).Replace("RETIME", write));

        string[] videos = ["www.youtube.com/watch?v=kJQP7kiw5Fk", "www.youtube.com/watch?v=JGwWNGJdvx8", "www.youtube.com/watch?v=9bZkp7q19f0", "music.youtube.com/watch?v=lYBUbBu4W08", "www.youtube.com/watch?v=RgKAFK5djSk", "www.youtube.com/watch?v=OPf0YbXqDm0"];
        Random.Shared.Shuffle(videos); var end = Environment.TickCount64 + 120_000;
        for (var i = 0; i < 18 && Environment.TickCount64 < end; i++)
        {
            var start = i % 3 == 2 ? 0 : 60; var address = videos[i % videos.Length] + (start > 0 ? $"&t={start}s" : "");
            core.Navigate("https://" + address);
            await JsUntil(browser, $"location.href.includes('{address}')&&!!window.__begin&&!!window.__begin.later", 45_000);
            var raw = JsonSerializer.Deserialize<string>(await Js(browser, "JSON.stringify(window.__begin||null)"))!; using var it = JsonDocument.Parse(raw);
            if (it.RootElement.ValueKind != JsonValueKind.Object || it.RootElement.GetProperty("later") is not { ValueKind: JsonValueKind.Object } later) { Say($"NOT TESTED  {address}: {raw}"); continue; }
            var read = it.RootElement.GetProperty("read").EnumerateArray().Select(x => x.GetInt32()).ToArray(); var at = later.GetProperty("at").GetDouble();
            Check($"{address}{(it.RootElement.GetProperty("ad").GetBoolean() ? ", after an ad" : "")}: only its own time is read, and the time it takes holds",
                read.All(x => x >= start && x <= start + 1) && at is > 91 and < 95 && later.GetProperty("plays").GetBoolean(), $"read {string.Join(",", read)}; taken with {it.RootElement.GetProperty("taken")}; 2.5 s later {later}");
        }
    }
}
