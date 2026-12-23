using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// What YouTube does to a video by itself in its first seconds, with nobody there: PiPlay's rules for a return rest on it. A speed, a
/// sound or a pause that changes after the video has begun to play counts as somebody's pick. The probe only watches.
/// </summary>
internal static partial class Program
{
    static async Task WatchScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); var core = browser.CoreWebView2; core.IsMuted = true; LetItLeave(core);
        string[] pages = ["www.youtube.com/watch?v=aqz-KE-bpKQ", "www.youtube.com/watch?v=eRsGyueVLvQ&t=200s", "www.youtube.com/watch?v=kJQP7kiw5Fk&t=60s", "www.youtube.com/watch?v=9bZkp7q19f0&t=60s", "www.youtube.com/watch?v=jNQXAC9IVRw", "www.youtube.com/watch?v=JGwWNGJdvx8", "music.youtube.com/watch?v=lYBUbBu4W08", "www.youtube.com/shorts/3jOPks7goKk", "www.youtube.com/watch?v=LuKwFajn37U", "www.youtube.com/watch?v=R6MlUcmOul8", "www.youtube.com/watch?v=OPf0YbXqDm0&t=60s"];
        int begun = 0; var late = 0; var changed = new List<string>(); var stood = new List<string>(); var skew = Ms; var there = (long)System.Text.Json.JsonSerializer.Deserialize<double>(await Js(browser, "Date.now()")); Say($"     the page's clock is {there - skew} to {there - Ms} ms off the probe's");
        foreach (var page in pages)
        {
            Case(page); var from = Ms; core.Navigate("https://" + page); await Until(() => s_seen.Any(x => x.At >= from && x.What == "Source: ContentLoading"), 10_000);
            bool Plays(Seen x) => x.At >= from && x.Page.StartsWith("Source") && x.What == "playing" && !x.State.Contains(" AD"); await Until(() => s_seen.Any(Plays), 75_000); var first = s_seen.FirstOrDefault(Plays);
            if (first is null) { NotTested($"{page}: it did not play", await SayNow(browser)); continue; }
            var start = s_seen.Where(x => x.At >= from && x.At <= first.At && x.Page == first.Page).OrderBy(x => x.At).ToList(); var picture = start.Where(x => x.State.Contains("unplayed") && x.State.Contains(" paused") && !x.State.Contains(" AD") && System.Text.RegularExpressions.Regex.IsMatch(x.State, "ready [2-4]")).ToList();
            stood.AddRange(picture.Take(1).Select(x => $"{page}: {first.At - x.At} ms before it plays")); Say($"     before it plays: {string.Join("; ", start.Where(x => x.What is "now" or "play" or "playing" or "emptied" or "loadstart").Select(x => $"{x.At - first.At} ms {(x.What == "now" ? "" : x.What + " ")}{System.Text.RegularExpressions.Regex.Match(x.State, @"( AD)?( unplayed)?  ready \d( seeking)?( paused)?").Value.Trim()}"))}");
            await Task.Delay(8000); var loading = s_seen.First(x => x.At >= from && x.What == "Source: ContentLoading").At; var loaded = s_seen.FirstOrDefault(x => x.At >= from && x.What == "Source: the page has loaded")?.At; begun++; if (loading < first.At) late++;
            var own = s_seen.Where(x => x.At > first.At && x.At <= first.At + 8000 && x.Page == first.Page && x.What is "ratechange" or "volumechange" or "pause" or "play" or "seeking" or "emptied").ToList();
            Say($"     it plays {first.At - loading} ms after ContentLoading{(loaded is { } l ? $", and its page has loaded {l - loading} ms after it" : "")}; after that YouTube itself: {(own.Count == 0 ? "nothing in 8 s" : string.Join("; ", own.Select(x => $"{x.At - first.At} ms {x.What}{(x.Of is { } of ? of.Muted ? " (muted)" : " (with sound)" : "")}")))}");
            changed.AddRange(own.Where(x => x.At <= first.At + 8000 && x.What is "ratechange" or "volumechange" or "pause").Select(x => $"{page}: {x.What} after {x.At - first.At} ms")); if (own.Count > 0) SayRecord(first.At - 300, 40, first.At);
        }
        Check("a video that YouTube starts by itself is never paused with a picture before that", stood.Count == 0, string.Join("; ", stood)); Check("ContentLoading comes before a video plays", begun > 0 && late == begun, $"{late} of {begun}"); Check("YouTube itself changes no speed, sound or pause after a video has begun to play", changed.Count == 0, string.Join("; ", changed));
    }
}
