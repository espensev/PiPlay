using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>Someone picks another video and acts at once, or PiPlay cannot tell from the address what plays.</summary>
internal static partial class Program
{
    const string Paused = "(()=>{const v=document.querySelector('#movie_player video');v.pause();return v.paused})()";
    static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // a mouse click takes too long to hit the moment
    static string VideoIn(string? address) => PiPlay.Services.YouTubeUrlHelper.TryParse(address, out var t) ? t.VideoId ?? "" : "";
    static async Task Closed() { Player?.Close(); await Until(() => Player is null, 8_000); }

    static async Task PickedScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton"); var auto = Named<ToggleButton>("AutoToggle");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.ScriptDialogOpening += (_, e) => e.Accept();
        async Task<bool> PlaysHere(string id) { for (var i = 0; i < 60; i++) { if (await Now(browser) is { Paused: false } n && n.Id == id && (n.At > 0.5 || n.Ad)) return true; await Task.Delay(100); } return false; }

        // 1. The open video is paused. Pick another one, pop it out at once, and close the Popout before PiPlay has read it.
        if (await At200(browser))
        {
            await Js(browser, Paused); await Js(browser, PickRecommendation); await Until(() => VideoIn(core.Source) != Bunny, 2_000); var picked = VideoIn(core.Source); Press(popOut);
            if (await Until(() => Player is { IsLoaded: true }, 12_000)) { await Mute(); var read = Player!.ReturnSecondsForTests; await Closed(); await Task.Delay(500); Check("a video picked while another was paused comes back playing", await PlaysHere(picked), $"picked {picked}; {await SayNow(browser)}; position read before closing: {read?.ToString() ?? "none"}"); }
            else Check("the Popout opens", false, Dialog()?.Title);
        }

        // 2. Popped out while paused, and another video picked in the Popout.
        if (await At200(browser))
        {
            await Js(browser, Paused); await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000); await Mute(); var page = PageOf(Player!);
            await JsUntil(page, "document.querySelectorAll('#related a[href*=\"/watch?v=\"]').length>0&&document.querySelector('#movie_player video').readyState>0", 20_000); await Task.Delay(3000);
            Say($"     popped out from a paused video: {await SayNow(page)}");   // YouTube starts a page that it opens by itself
            await Js(page, PickRecommendation); await Until(() => Player!.ReturnVideoId != Bunny, 3_000); var picked = Player!.ReturnVideoId!; await Closed(); await Task.Delay(500);
            Check("a video picked in that Popout comes back playing", await PlaysHere(picked), $"picked {picked}; {await SayNow(browser)}");
        }

        // 3. A pause as soon as the Popout plays, before its page has finished loading.
        if (await At200(browser))
        {
            await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000); await Mute(); var page = PageOf(Player!); var clock = Stopwatch.StartNew(); var paused = false;
            while (!paused && clock.ElapsedMilliseconds < 15_000) { paused = await Js(page, "(()=>{const v=document.querySelector('#movie_player video');if(!v||v.paused||!(v.played.length>0))return false;v.pause();return true})()") == "true"; if (!paused) await Task.Delay(8); }
            var before = Player!.ReturnSecondsForTests; var at = clock.ElapsedMilliseconds; await Until(() => Player?.ReturnSecondsForTests is not null, 10_000); await Task.Delay(1500);
            Check("a pause before PiPlay's first look holds", paused && before is null && await Now(page) is { Paused: true }, $"paused after {at} ms, first look by {clock.ElapsedMilliseconds - 1500} ms; {await SayNow(page)}"); await Closed();
        }

        // 4. YouTube Music with its player page closed: the address names no song, the canonical link the one before.
        core.Navigate("https://music.youtube.com/watch?v=lYBUbBu4W08"); await Task.Delay(1500);
        if (await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>0.5&&!document.querySelector('#movie_player.ad-showing')})()", 45_000))
        {
            await Task.Delay(5000);   // the queue comes later than the first song
            await Js(browser, "document.querySelector('ytmusic-player-bar .next-button').click()"); await Until(() => VideoIn(core.Source) is not ("" or "lYBUbBu4W08"), 8_000); await Task.Delay(1500);
            await Js(browser, "document.querySelector('.player-minimize-button, .toggle-player-page-button').click()"); await Until(() => VideoIn(core.Source) == "", 4_000);
            var canonical = JsonSerializer.Deserialize<string>(await Js(browser, "document.querySelector('link[rel=canonical]').href")); var plays = (await Now(browser))?.Id; Press(popOut); await Until(() => Player is { IsLoaded: true }, 12_000);
            var what = $"plays {plays}, address {core.Source}, canonical {canonical}, Popout {Player?.CurrentLiveUrl ?? Dialog()?.Title}";
            if (VideoIn(core.Source) != "" || plays is null || VideoIn(canonical) == plays) Say($"NOT TESTED  YouTube Music: the canonical link was not behind   [{what}]");
            else Check("with the Music page closed, the song that plays is popped out", VideoIn(Player?.CurrentLiveUrl) == plays, what);
            await Mute(); Dialog()?.Close(); await Closed();
        }
        else Say("NOT TESTED  YouTube Music: the song did not start");

        // 5. A player that never takes the address's name.
        if (await At200(browser))
        {
            await Click(auto); await Until(() => Player is { IsLoaded: true }, 12_000); await Closed(); await Task.Delay(1000);   // Auto takes the open video first
            await Js(browser, "document.querySelector('#movie_player').getVideoData=()=>({video_id:'AAAAAAAAAAA'})"); await Js(browser, PickRecommendation); var clock = Stopwatch.StartNew();
            var opened = await Until(() => Player is { IsLoaded: true }, 20_000); await Mute();
            Check("Auto still opens a video whose player gives it another name", opened && clock.ElapsedMilliseconds > 9_000, $"after {clock.ElapsedMilliseconds} ms: {Player?.CurrentLiveUrl}"); await Closed();
        }

        // 6. A clip: only its player names the video.
        if (auto.IsChecked == true) await Click(auto);
        core.Navigate("https://www.youtube.com/clip/UgytZKpehg-hEMBSn3F4AaABCQ"); await Task.Delay(2500);
        if (await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return location.pathname.startsWith('/clip/')&&!!v&&!v.paused&&v.currentTime>29.5&&!document.querySelector('#movie_player.ad-showing')})()", 30_000))
        {
            var there = await Now(browser); Check("on a clip, Pop out video is on", popOut.IsEnabled, popOut.ToolTip); await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000);
            Check("a clip's whole video is popped out, where the clip is", VideoIn(Player?.CurrentLiveUrl) == there?.Id && SecondsIn(Player?.CurrentLiveUrl) is >= 29 and < 45, $"{Player?.CurrentLiveUrl ?? Dialog()?.Title}; the clip: {there}");
            if (Player is not null)
            {
                await Mute(); var page = PageOf(Player); await JsUntil(page, Plays, 20_000);
                if (await Seek(page, 200) && await Until(() => Player?.ReturnSecondsForTests >= 200, 15_000)) { await Closed(); await Task.Delay(500); Check("closing it shows that video in the main window, at the Popout's position", await PlaysHere(there!.Value.Id!) && await Until(() => VideoIn(core.Source) == there.Value.Id, 5_000) && await Now(browser) is { } back && (back.Ad || back.At is > 199 and < 215), $"{core.Source}; {await SayNow(browser)}"); }
                await Closed();
            }
        }
        else Say("NOT TESTED  a clip: it did not play");
    }
}
