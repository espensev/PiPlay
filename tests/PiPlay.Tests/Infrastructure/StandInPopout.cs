using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// A Popout on a <see cref="StandInBrowser"/>, hosted by the main window, on a clock that the test moves.
/// It says in one place what each part of PiPlay calls the view.
/// </summary>
internal sealed class StandInPopout
{
    public static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";
    public static readonly string First = Watch("trackAAAA01");
    public static readonly string Second = Watch("trackBBBB02");

    public readonly StandInBrowser Browser = new();
    public readonly PlayerWindow Window;
    public readonly Models.AppSettings Settings = new();
    public readonly MainWindow Main;

    /// <summary>What the main window's card was told, in order.</summary>
    public readonly List<PopoutPresentation> Told = [];

    public readonly TestTime Time = new();
    public long Now => Time.Now;

    /// <param name="start">What the browser does when the Popout starts it.</param>
    public StandInPopout(PopoutPresentation asked = PopoutPresentation.Standard, bool loaded = true,
        Action<StandInBrowser>? page = null, Func<Task>? start = null, bool autoHide = false)
    {
        Window = new PlayerWindow(null!, First, topmost: false, null, 960, 540, presentation: asked, stripAutoHide: autoHide)
        {
            Time = Time,
            StartBrowserForTests = start ?? (() =>
            {
                Browser.OpenIn((WebView2)Window!.FindName("Player"));
                return Task.CompletedTask;
            }),
            // For a test that has to show it.
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -30_000, Top = -30_000, ShowActivated = false,
        };
        Window.ViewOrPinChanged += (_, _) => Told.Add(Window.Presentation);
        Main = new MainWindow(Settings);
        Main.AttachPlayerForTests(Window);
        page?.Invoke(Browser);
        _ = Window.InitializePlayerAsync();
        Browser.Settle();
        if (loaded) Browser.Load();
    }

    public static void Run(Action<StandInPopout> test, PopoutPresentation asked = PopoutPresentation.Standard,
        bool loaded = true, Action<StandInBrowser>? page = null, bool autoHide = false) => StaTestThread.Invoke(() =>
    {
        var popout = new StandInPopout(asked, loaded, page, autoHide: autoHide);
        try { test(popout); }
        finally { popout.Close(); }
    });

    public void Close()
    {
        Window.Close();
        Main.AttachPlayerForTests(null);
        Main.Close();
    }

    public void Press()
    {
        PopoutView.Press(Window);
        Browser.Settle();
    }

    public void PressOnLine()
    {
        UiInput.Click(LineButton);
        Browser.Settle();
    }

    /// <summary>Time passes, and the window's second hand does not look at it.</summary>
    public void Pass(int milliseconds) => Time.Pass(milliseconds);

    /// <summary>Time passes, as the window's own second hand sees it while that runs.</summary>
    public void After(int milliseconds)
    {
        for (var end = Now + milliseconds; Now < end;)
        {
            Pass((int)Math.Min(1_000, end - Now));
            if (Window.IsWatchingForTests) Window.Watch();
            Browser.Settle();
        }
    }

    /// <summary>For what goes through other threads and comes back in its own time.</summary>
    public void Until(Func<bool> done)
    {
        for (var tries = 0; tries < 500 && !done(); tries++)
        {
            StaTestThread.PumpFor(10);
            Browser.Settle();
        }
        Assert.True(done());
    }

    // --- What a user can see and a screen reader can read ---

    public T Named<T>(string name) where T : class => (T)Window.FindName(name);
    public string? Line => Named<Border>("PopoutNotice").Visibility == Visibility.Visible
        ? Named<TextBlock>("PopoutNoticeText").Text : null;
    public Button LineButton => Named<Button>("PopoutNoticeButton");
    public string? LineAnswer => Line is not null && LineButton.Visibility == Visibility.Visible ? LineButton.Content as string : null;
    public bool HasBar => Named<Border>("ChromeStrip").Visibility == Visibility.Visible;

    /// <summary>
    /// The button, its state and name for a screen reader, its tooltip, the main window's card and the last
    /// thing the card was told all name this view, and the bar is there for Standard and away for Focused.
    /// </summary>
    /// <param name="barStandsIn">Focused, on the way from one page to the next.</param>
    public void Says(PopoutPresentation view, string? line = null, bool barStandsIn = false)
    {
        var focused = view == PopoutPresentation.Focused;
        var button = Named<ToggleButton>("PresentationToggle");
        var reader = UIElementAutomationPeer.CreatePeerForElement(button);
        var label = focused ? "Switch to Standard view" : "Switch to Focused view";
        Assert.Equal(
            (view, focused, label, label, focused ? ToggleState.On : ToggleState.Off, view.ToString(), !focused || barStandsIn, line),
            (Window.Presentation, button.IsChecked, button.ToolTip, reader.GetName(), ((IToggleProvider)reader).ToggleState,
             ((TextBlock)Main.FindName("PlaceholderStateText")).Text.Split(' ')[0], HasBar, Line));
        if (Told.Count > 0) Assert.Equal(view, Told[^1]);
    }

    /// <summary>
    /// One of the two ends there are. Focused with both, the page's buttons and the way to move the window by
    /// its video, or Standard with nothing of the buttons left in the page.
    /// </summary>
    public void EndsIn(PopoutPresentation view, string? line = null)
    {
        Says(view, line);
        Assert.Equal(view == PopoutPresentation.Focused, Browser.HasOverlay);
        if (view != PopoutPresentation.Focused) return;
        Assert.True(Browser.CanDrag, "The window can be moved by its video.");
        // The star and the Pin say in the page what they say on the bar.
        Assert.Equal((Equals(Named<Button>("SaveProfileButton").Tag, "Saved"), Window.Topmost), Browser.StarAndPin);
    }
}
