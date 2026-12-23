using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Theme;

internal static partial class Program
{
    static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) yield return t; foreach (var d in All<T>(c)) yield return d; } }
    static string Card() => string.Join(" | ", All<TextBlock>(Named<FrameworkElement>("PlaceholderCard")).Where(t => t.IsVisible && t.Text.Length > 0).Select(t => t.Text));
    static string Box() { var b = Named<TextBox>("UrlBox"); return $"\"{b.Text}\", hint \"{TextBoxHint.GetText(b)}\", {(b.IsEnabled ? "on" : "off")}"; }
    static string PopOut() { var b = Named<Button>("PopOutButton"); return $"{(b.IsEnabled ? "on" : "off")}, \"{b.ToolTip}\""; }
    static async Task Chord(Key modifier, Key key) { var m = (byte)KeyInterop.VirtualKeyFromKey(modifier); Native.Key(m, true); await Press(key); Native.Key(m, false); await Task.Delay(60); }
    static async Task Type(string text) { foreach (var c in text) { Native.PostMessageW(Native.GetFocus(), 0x102, (IntPtr)c, (IntPtr)1); await Task.Delay(12); } await Task.Delay(120); }

    static async Task WindowScenario()
    {
        WebView2 browser() => Named<WebView2>("Browser"); string at() { try { return browser().CoreWebView2?.Source ?? ""; } catch (Exception e) { return e.GetType().Name; } }
        var box = Named<TextBox>("UrlBox"); var pop = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser().CoreWebView2 is not null, 15_000)); browser().CoreWebView2.IsMuted = true;
        await Until(() => pop.IsEnabled, 15_000); await Task.Delay(700);
        Check("on a video the box shows its address and Pop out is on", box.Text.Contains(Bunny) && pop.IsEnabled, $"{Box()}; Pop out {PopOut()}");

        await Click(Named<Button>("HomeButton")); await Until(() => at().TrimEnd('/') == "https://www.youtube.com", 10_000); await Task.Delay(900);
        Check("on Home the box is empty with its hint, and Pop out is off", box.Text == "" && !pop.IsEnabled, $"{Box()}; Pop out {PopOut()}"); Shot("window-home", s_main);
        await Chord(Key.LeftCtrl, Key.L); Check("Ctrl+L goes to the box", box.IsKeyboardFocused, Focused()); await Type("half typed"); Check("typing works", box.Text == "half typed", Box());
        await Press(Key.Escape); Check("Escape empties it again on Home", box.Text == "", Box());
        await Chord(Key.LeftCtrl, Key.L); Check("Ctrl+L goes back to the box right after Escape", box.IsKeyboardFocused, Focused()); if (!box.IsKeyboardFocused) await Click(box);
        await Type("caminandes 3 llamigos"); Check("a search is typed", box.Text == "caminandes 3 llamigos", Box()); await Press(Key.Enter); await Until(() => at().Contains("/results"), 10_000); await Task.Delay(1500);
        Check("a search shows its address, and Pop out stays off", box.Text.Contains("/results") && !pop.IsEnabled, $"{Box()}; Pop out {PopOut()}");
        var picked = await OpenFromList(browser(), "ytd-video-renderer a#thumbnail[href*=\"/watch\"], ytd-video-renderer a[href*=\"/watch\"]"); if (!picked) browser().CoreWebView2.Navigate($"https://www.youtube.com/watch?v={Bunny}");
        await Until(() => at().Contains("/watch"), 10_000); await Task.Delay(1500); var video = at();
        if (picked) Check("a video opened inside YouTube turns Pop out on", box.Text.Contains("/watch") && pop.IsEnabled, $"{Box()}; Pop out {PopOut()}"); else NotTested("a video opened inside YouTube turns Pop out on", "something plays on the search page, or it lists nothing");

        await Click(pop); Check("the Popout opens", await Until(() => Player is { IsLoaded: true }, 12_000)); if (Player is null) return; var p = Player; await Mute(); var page = PageOf(p);
        await JsUntil(page, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&v.currentTime>0})()", 12_000); await Task.Delay(1200);
        Check("the box is empty, off and says why", box.Text == "" && !box.IsEnabled, Box()); Say("     card: " + Card()); Shot("window-card", s_main);
        Native.SetWindowPos(Hwnd(p), IntPtr.Zero, 70, 780, 640, 360, 0x14); await Hover((FrameworkElement)p.FindName("PinToggle"));
        var was = Card(); await Click((FrameworkElement)p.FindName("PinToggle")); Check("the card follows the pin", Card() != was, Card()); was = Card();
        await Hover((FrameworkElement)p.FindName("PresentationToggle")); await Click((FrameworkElement)p.FindName("PresentationToggle")); await JsUntil(page, $"(()=>{{const o={Overlay};return !!o&&!o.hidden}})()", 8_000); await Task.Delay(400);
        Check("and the view", Card() != was, Card());
        const string star = "document.querySelector('[data-action=saveProfile]')?.getAttribute('aria-label')";
        Check("an unsaved video offers Save as profile in the Popout and on the card", (await Js(page, star)).Contains("Save as profile") && Card().Contains("Save as profile"), $"{await Js(page, star)}; card: {Card()}");
        Settings.Profiles.Add(new PiPlay.Models.Profile { Name = "Saved now", Url = video }); s_main.UpdateSourceCommandAvailabilityForTests(); await Task.Delay(700);
        Check("a saved video changes the star in the Popout and the card's button", (await Js(page, star)).Contains("Saved") && Card().Contains("Edit profile"), $"{await Js(page, star)}; card: {Card()}"); Shot("window-card-saved", s_main);

        // The browser dies with a Popout open.
        var id = (int)page.CoreWebView2.BrowserProcessId; System.Diagnostics.Process.GetProcessById(id).Kill(true); await Task.Delay(1500);
        Check("a browser crash shows the recovery panel", Named<FrameworkElement>("RuntimeErrorPanel").IsVisible, $"Popout {(Player is null ? "closed" : "open")}; {Box()}; Pop out {PopOut()}"); Shot("window-crash", s_main);
        var retry = All<Button>(Named<FrameworkElement>("RuntimeErrorPanel")).First(b => b.IsVisible && (b.Content as string) == "Retry"); await Click(retry);
        Check("Retry returns to the video", await Until(() => at().Contains("/watch"), 20_000), at()); if (browser().CoreWebView2 is { } c) c.IsMuted = true; await Task.Delay(1500);
        Check("and the box shows it again", box.Text.Contains("/watch") && box.IsEnabled && pop.IsEnabled, $"{Box()}; Pop out {PopOut()}");
    }
}
