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
              if (RETIME) {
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

    static async Task BeginScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        core.Settings.AreDefaultScriptDialogsEnabled = false; core.ScriptDialogOpening += (_, e) => e.Accept();   // YouTube Music asks before it is left
        await core.AddScriptToExecuteOnDocumentCreatedAsync(FromTheFirstMoment.Replace("READ", YouTubeDomBridge.ReadStateScript.Trim()).Replace("RETIME", YouTubeDomBridge.BuildRetimeScript(90, 1)));

        string[] videos = ["www.youtube.com/watch?v=kJQP7kiw5Fk", "www.youtube.com/watch?v=JGwWNGJdvx8", "www.youtube.com/watch?v=9bZkp7q19f0", "music.youtube.com/watch?v=lYBUbBu4W08", "www.youtube.com/watch?v=RgKAFK5djSk", "www.youtube.com/watch?v=OPf0YbXqDm0"];
        Random.Shared.Shuffle(videos); var end = Environment.TickCount64 + 200_000;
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
