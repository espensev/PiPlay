using System.Text.Json;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>
/// A video comes back while the main window shows a real ad: the ad is left alone, the position follows it. The probe touches no ad and
/// makes none; what it can only make up is in the scenario `offline-ads`.
/// </summary>
internal static partial class Program
{
    static async Task<(double At, bool Ad, bool Paused, string? Id, double? Content)?> Now(WebView2 v)
    {
        var raw = JsonSerializer.Deserialize<string>(await Js(v, "(()=>{" + Found + "return v?JSON.stringify([v.currentTime,p.matches('.ad-showing,.ad-interrupting'),v.paused,ask(()=>p.getVideoData().video_id),ask(()=>p.getCurrentTime())]):null})()")); if (raw is null) return null;
        var x = JsonDocument.Parse(raw).RootElement; return (x[0].GetDouble(), x[1].GetBoolean(), x[2].GetBoolean(), x[3].GetString(), x[4].ValueKind == JsonValueKind.Number ? x[4].GetDouble() : null);
    }
    static async Task<string> SayNow(WebView2 v) => await Now(v) is { } n ? $"{n.Id} at {n.At:0.0}{(n.Ad ? $" (ad; the video at {n.Content:0.0})" : "")}{(n.Paused ? ", paused" : "")}" : "no video";

    const string AdPlays = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&p.matches('.ad-showing,.ad-interrupting')&&!v.paused&&v.currentTime>1})()";
    const string AdIsOver = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&!p.matches('.ad-showing,.ad-interrupting')&&v.readyState>0})()";
    const string VideoPlays = "(()=>{const p=document.querySelector('#movie_player'),v=p&&p.querySelector('video');return !!v&&!v.paused&&v.currentTime>1&&!p.matches('.ad-showing,.ad-interrupting')})()";

    static async Task AdScenario() { await RealAdScenario(); await RealAdScenario(start: 60); }

    /// <summary>Whether an ad comes is YouTube's choice. Songs and much watched videos have the best chance.</summary>
    /// <param name="start">The seconds that the address names, or 0 for an address without a time.</param>
    static async Task RealAdScenario(int start = 0)
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true; LetItLeave(core);

        string[] addresses = ["music.youtube.com/watch?v=lYBUbBu4W08", "www.youtube.com/watch?v=kJQP7kiw5Fk", "music.youtube.com/watch?v=fJ9rUzIMcZQ", "www.youtube.com/watch?v=JGwWNGJdvx8", "www.youtube.com/watch?v=9bZkp7q19f0"];
        Random.Shared.Shuffle(addresses);   // another run meets another ad
        foreach (var address in addresses)
        {
            Case($"{address}{(start > 0 ? $" from {start} s" : "")}"); core.Navigate("https://" + address + (start > 0 ? $"&t={start}s" : "")); await Task.Delay(2500);
            if (!await JsUntil(browser, AdPlays, 8_000)) { Say($"     no ad: {await SayNow(browser)}"); continue; }
            var before = await Now(browser); Say($"     a real ad: {await SayNow(browser)}"); await Click(popOut);
            if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check("the Popout opens during an ad", false, Dialog()?.Title); return; }
            Check("the Popout starts where the video does, not at the ad's time", (SecondsIn(Player!.CurrentLiveUrl) ?? 0) == start, Player.CurrentLiveUrl); await Mute(); var popout = PageOf(Player);
            if (!await JsUntil(popout, VideoPlays, 60_000) || !await Seek(popout, before!.Value.Id, 90)) { Say("     the Popout itself kept showing ads"); await Closed(); continue; }
            await Until(() => Player?.ReturnSecondsForTests >= 90, 15_000);   // PiPlay reads the page once it has finished loading
            var closed = Ms; await Closed(); await Task.Delay(700); var back = await Now(browser);
            Check("back in the main window the ad is still there, where it was", back is { Ad: true, Paused: false } && back.Value.At >= before.Value.At - 1, await SayNow(browser));
            if (await JsUntil(browser, AdIsOver, 60_000))
            {
                await Task.Delay(900);
                Check("after the real ad the video goes on where the Popout was", await Now(browser) is { At: > 89 and < 100 }, await SayNow(browser));
            }
            else NotTested("what follows the ad, which runs longer than a minute", await SayNow(browser));
            SayRecord(closed); return;
        }
        NotTested($"a real ad{(start > 0 ? $" before a video from {start} s" : "")}", "none came");
    }

    /// <summary>YouTube Music asks before it is left.</summary>
    static void LetItLeave(Microsoft.Web.WebView2.Core.CoreWebView2 core) { if (!core.Settings.AreDefaultScriptDialogsEnabled) return; core.Settings.AreDefaultScriptDialogsEnabled = false; core.ScriptDialogOpening += (_, e) => e.Accept(); }
}
