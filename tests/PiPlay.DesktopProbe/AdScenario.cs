using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>A video comes back while the main window shows an ad: the ad is left alone, the position follows it.</summary>
internal static partial class Program
{
    // [time, ad showing, paused, own video, content time]
    const string Clock = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');if(!v)return 'null';let t=null,id=null;try{t=p.getCurrentTime();id=p.getVideoData().video_id}catch(e){}return JSON.stringify([v.currentTime,p.classList.contains('ad-showing'),v.paused,id,t])})()";
    static async Task<(double At, bool Ad, bool Paused, string? Id, double? Content)?> Now(WebView2 v)
    {
        var raw = JsonSerializer.Deserialize<string>(await Js(v, Clock)); if (raw is null or "null") return null;
        var x = JsonDocument.Parse(raw).RootElement; return (x[0].GetDouble(), x[1].GetBoolean(), x[2].GetBoolean(), x[3].GetString(), x[4].ValueKind == JsonValueKind.Number ? x[4].GetDouble() : null);
    }
    static async Task<string> SayNow(WebView2 v) => await Now(v) is { } n ? $"{n.Id} at {n.At:0.0}{(n.Ad ? $" (ad; the video at {n.Content:0.0})" : "")}{(n.Paused ? ", paused" : "")}" : "no video";

    /// <summary>YouTube's own mark for an ad, on a video that has none.</summary>
    static Task<string> MarkAd(WebView2 v, bool on) => Js(v, $"document.querySelector('#movie_player').classList.toggle('ad-showing',{(on ? "true" : "false")})");

    static async Task<bool> PopOutAt(WebView2 browser, Button popOut, int source, int popout)
    {
        browser.CoreWebView2.Navigate($"https://www.youtube.com/watch?v={Bunny}"); await Task.Delay(1500); await JsUntil(browser, PlaysWithLinks, 20_000); await Clean(browser);
        if (!await Seek(browser, source)) return false;
        await Task.Delay(700); await Click(popOut); if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check("the Popout opens", false, Dialog()?.Title); return false; }
        await Mute(); var page = PageOf(Player!); await JsUntil(page, Plays, 20_000); if (!await Seek(page, popout)) return false;
        // PiPlay reads the page once it has finished loading.
        if (!await Until(() => Player?.ReturnSecondsForTests >= popout, 15_000)) { Check("PiPlay reads the Popout's position", false, Player?.ReturnSecondsForTests); return false; }
        await Task.Delay(1200); return true;
    }

    static async Task AdScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        core.ScriptDialogOpening += (_, e) => e.Accept(); core.Settings.AreDefaultScriptDialogsEnabled = false;   // YouTube Music asks before it is left

        // 1. The mark comes and goes.
        if (await PopOutAt(browser, popOut, 100, 200))
        {
            await MarkAd(browser, true); Player!.Close(); await Until(() => Player is null, 8_000); await Task.Delay(2500);
            var during = await Now(browser); Check("during the ad the time is left alone, and it plays on", during is { At: > 98 and < 115, Paused: false, Ad: true }, await SayNow(browser));
            Check("the button is ready again meanwhile", popOut.IsEnabled && Equals(popOut.ToolTip, "Pop out the current video"), popOut.ToolTip);
            await MarkAd(browser, false); await Task.Delay(800);
            Check("after the ad the video goes on where the Popout was", await Now(browser) is { At: > 199 and < 210, Paused: false }, await SayNow(browser));
            await Seek(browser, 300); await Task.Delay(1500); Check("only once: a jump of one's own stays", await Now(browser) is { At: > 299 and < 310 }, await SayNow(browser));
        }

        // 2. Another video is opened meanwhile.
        if (await PopOutAt(browser, popOut, 100, 200))
        {
            await MarkAd(browser, true); Player!.Close(); await Until(() => Player is null, 8_000); await Task.Delay(800);
            await Js(browser, PressNext); await JsUntil(browser, $"(()=>{{try{{return document.querySelector('#movie_player').getVideoData().video_id!=='{Bunny}'}}catch(e){{return false}}}})()", 8_000);
            await MarkAd(browser, false); await Task.Delay(2500); var next = await Now(browser);
            Check("another video is not moved", next is { } n && n.Id != Bunny && (n.Ad ? n.Content : n.At) < 60, await SayNow(browser));
        }

        // 3. Popped out again before the ad is over.
        if (await PopOutAt(browser, popOut, 100, 200))
        {
            await MarkAd(browser, true); Player!.Close(); await Until(() => Player is null, 8_000); await Task.Delay(800); await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000);
            Check("a new Popout starts at the position that was waiting", SecondsIn(Player?.CurrentLiveUrl) is >= 199 and < 210, Player?.CurrentLiveUrl);
            await MarkAd(browser, false); await Mute(); await Task.Delay(1500); Check("and the main window stays silent", await Now(browser) is { Paused: true }, await SayNow(browser)); Player?.Close(); await Until(() => Player is null, 8_000); await Task.Delay(500);
        }

        // 4. A real one.
        await RealAdScenario();
    }

    // [time of the element, ad showing, playing, something loaded]
    const string AdPlays = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&p.classList.contains('ad-showing')&&!v.paused&&v.currentTime>1})()";
    const string AdIsOver = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&!p.classList.contains('ad-showing')&&v.readyState>0})()";
    const string VideoPlays = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&!v.paused&&v.currentTime>1&&!p.classList.contains('ad-showing')})()";

    /// <summary>Whether an ad comes is YouTube's choice. Songs and much watched videos have the best chance.</summary>
    /// <param name="start">The seconds that the address names, or 0 for an address without a time.</param>
    static async Task RealAdScenario(int start = 0)
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true;
        core.Settings.AreDefaultScriptDialogsEnabled = false; core.ScriptDialogOpening += (_, e) => e.Accept();

        string[] addresses = ["music.youtube.com/watch?v=lYBUbBu4W08", "www.youtube.com/watch?v=kJQP7kiw5Fk", "music.youtube.com/watch?v=fJ9rUzIMcZQ", "www.youtube.com/watch?v=JGwWNGJdvx8", "www.youtube.com/watch?v=9bZkp7q19f0"];
        Random.Shared.Shuffle(addresses);   // another run meets another ad
        foreach (var address in addresses)
        {
            core.Navigate("https://" + address + (start > 0 ? $"&t={start}s" : "")); await Task.Delay(2500);
            if (!await JsUntil(browser, AdPlays, 8_000)) { Say($"     no ad at {address}: {await SayNow(browser)}"); continue; }
            await Js(browser, MoveRecorder); var zero = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var before = await Now(browser); Say($"     a real ad at {address}: {await SayNow(browser)}"); await Click(popOut);
            if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check("the Popout opens during an ad", false, Dialog()?.Title); return; }
            Check("the Popout starts where the video does, not at the ad's time", (SecondsIn(Player!.CurrentLiveUrl) ?? 0) == start, Player.CurrentLiveUrl); await Mute(); var popout = PageOf(Player);
            if (!await JsUntil(popout, VideoPlays, 60_000) || !await Seek(popout, 90)) { Say("     the Popout itself kept showing ads"); Player?.Close(); await Until(() => Player is null, 8_000); continue; }
            await Until(() => Player?.ReturnSecondsForTests >= 90, 15_000);   // PiPlay reads the page once it has finished loading
            Player!.Close(); await Until(() => Player is null, 8_000); await Task.Delay(700); var back = await Now(browser);
            Check("back in the main window the ad is still there, where it was", back is { Ad: true, Paused: false } && back.Value.At >= before!.Value.At - 1, await SayNow(browser));
            if (await JsUntil(browser, AdIsOver, 60_000))
            {
                await Task.Delay(900);
                Check("after the real ad the video goes on where the Popout was", await Now(browser) is { At: > 89 and < 100 }, await SayNow(browser));
            }
            else Say($"NOT TESTED  what follows the ad, which runs longer than a minute: {await SayNow(browser)}");
            await SayMoves(browser, zero); return;
        }
        Say("NOT TESTED  a real ad: none came");
    }
}
