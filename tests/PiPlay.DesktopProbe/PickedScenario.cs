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
    static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // a mouse click takes too long to hit the moment
    static string VideoIn(string? address) => PiPlay.Services.YouTubeUrlHelper.TryParse(address, out var t) ? t.VideoId ?? "" : "";
    static async Task Closed() { Player?.Close(); await Until(() => Player is null, 8_000); }

    static async Task PickedScenario()
    {
        var browser = Named<WebView2>("Browser"); var popOut = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; LetItLeave(core);
        async Task<bool> PlaysHere(string id) { for (var i = 0; i < 60; i++) { if (await Now(browser) is { Paused: false } n && n.Id == id && (n.At > 0.5 || n.Ad)) return true; await Task.Delay(100); } return false; }

        // 1. The open video is paused. Pick another one, pop it out at once, and close the Popout before PiPlay has read it.
        if (await At200(browser) && await Pause(browser, Bunny) && await Send(browser, Bunny, "a recommendation", PickRecommendation) is not (null or "none"))
        {
            await Until(() => VideoIn(core.Source) != Bunny, 2_000); var picked = VideoIn(core.Source); Press(popOut);
            if (await Until(() => Player is { IsLoaded: true }, 12_000)) { await Mute(); var read = Player!.ReturnSecondsForTests; await Closed(); await Task.Delay(500); Check("a video picked while another was paused comes back playing", await PlaysHere(picked), $"picked {picked}; {await SayNow(browser)}; position read before closing: {read?.ToString() ?? "none"}"); }
            else Check("the Popout opens", false, Dialog()?.Title);
        }
        else NotTested("a video picked while another was paused");

        // 2. Popped out while paused, and another video picked in the Popout.
        if (await At200(browser) && await Pause(browser, Bunny))
        {
            await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000); await Mute(); var page = PageOf(Player!);
            await JsUntil(page, "document.querySelectorAll('#related a[href*=\"/watch?v=\"]').length>0&&document.querySelector('#movie_player video').readyState>0", 20_000); await Task.Delay(3000);
            Say($"     popped out from a paused video: {await SayNow(page)}");   // YouTube starts a page that it opens by itself
            if (await Send(page, Bunny, "a recommendation", PickRecommendation, 5_000) is null or "none") { NotTested("a video picked in a Popout that came up paused"); await Closed(); }
            else { await Until(() => Player!.ReturnVideoId != Bunny, 3_000); var picked = Player!.ReturnVideoId!; await Closed(); await Task.Delay(500); Check("a video picked in that Popout comes back playing", await PlaysHere(picked), $"picked {picked}; {await SayNow(browser)}"); }
        }
        else NotTested("a video picked in a Popout that came up paused");

        // 3. A pause as soon as the Popout plays, before its page has finished loading.
        if (await At200(browser))
        {
            await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000); await Mute(); var page = PageOf(Player!); var clock = Stopwatch.StartNew(); var paused = await Pause(page, Bunny, 15_000);
            var before = Player!.ReturnSecondsForTests; var at = clock.ElapsedMilliseconds; await Until(() => Player?.ReturnSecondsForTests is not null, 10_000); await Task.Delay(1500);
            if (!paused || before is not null) NotTested("a pause before PiPlay's first look holds", $"paused {paused} after {at} ms, PiPlay had read {before?.ToString() ?? "nothing"}");
            else Check("a pause before PiPlay's first look holds", await Now(page) is { Paused: true }, $"paused after {at} ms, first look by {clock.ElapsedMilliseconds - 1500} ms; {await SayNow(page)}"); await Closed();
        }

        // 4. YouTube Music with its player page closed: the address names no song, the canonical link the one before.
        core.Navigate("https://music.youtube.com/watch?v=lYBUbBu4W08"); await Task.Delay(1500);
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>0.5&&!document.querySelector('#movie_player.ad-showing')})()", 45_000); await Task.Delay(5000);   // the queue comes later than the first song
        if (await Send(browser, "lYBUbBu4W08", "the next song", "document.querySelector('ytmusic-player-bar .next-button').click(); return 'pressed'", 30_000) is not null)
        {
            await Until(() => VideoIn(core.Source) is not ("" or "lYBUbBu4W08"), 8_000); await Task.Delay(1500);
            await Send(browser, VideoIn(core.Source), "closes the player page", "document.querySelector('.player-minimize-button, .toggle-player-page-button').click(); return 'pressed'", 20_000); await Until(() => VideoIn(core.Source) == "", 4_000);
            var canonical = JsonSerializer.Deserialize<string>(await Js(browser, "document.querySelector('link[rel=canonical]').href")); var plays = (await Now(browser))?.Id; Press(popOut); await Until(() => Player is { IsLoaded: true }, 12_000);
            var what = $"plays {plays}, address {core.Source}, canonical {canonical}, Popout {Player?.CurrentLiveUrl ?? Dialog()?.Title}";
            if (VideoIn(core.Source) != "" || plays is null || VideoIn(canonical) == plays) NotTested("YouTube Music: the canonical link was not behind", what);
            else Check("with the Music page closed, the song that plays is popped out", VideoIn(Player?.CurrentLiveUrl) == plays, what);
            await Mute(); Dialog()?.Close(); await Closed();
        }
        else NotTested("YouTube Music: the song did not start");

        // 5. A clip: only its player names the video.
        core.Navigate("https://www.youtube.com/clip/UgytZKpehg-hEMBSn3F4AaABCQ"); await Task.Delay(2500);
        if (await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return location.pathname.startsWith('/clip/')&&!!v&&!v.paused&&v.currentTime>29.5&&!document.querySelector('#movie_player.ad-showing')})()", 30_000))
        {
            var there = await Now(browser); Check("on a clip, Pop out video is on", popOut.IsEnabled, popOut.ToolTip); await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000);
            Check("a clip's whole video is popped out, where the clip is", VideoIn(Player?.CurrentLiveUrl) == there?.Id && SecondsIn(Player?.CurrentLiveUrl) is >= 29 and < 45, $"{Player?.CurrentLiveUrl ?? Dialog()?.Title}; the clip: {there}");
            if (Player is not null)
            {
                await Mute(); var page = PageOf(Player); await JsUntil(page, Plays, 20_000);
                if (!await Seek(page, there?.Id, 200)) NotTested("closing it shows that video in the main window, at the Popout's position");
                else if (await Until(() => Player?.ReturnSecondsForTests >= 200, 15_000)) { await Closed(); await Task.Delay(500); Check("closing it shows that video in the main window, at the Popout's position", await PlaysHere(there!.Value.Id!) && await Until(() => VideoIn(core.Source) == there.Value.Id, 5_000) && await Now(browser) is { } back && (back.Ad || back.At is > 199 and < 215), $"{core.Source}; {await SayNow(browser)}"); }
                await Closed();
            }
        }
        else NotTested("a clip: it did not play");
    }
}
