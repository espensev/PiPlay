using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>What the header makes of the page the Source is on: the address box and Pop out video.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SourceAddressTests
{
    private const string Home = "https://www.youtube.com/";
    private const string Channel = "https://www.youtube.com/@name";
    private const string Video = "https://www.youtube.com/watch?v=trackAAAA01";
    private const string OtherVideo = "https://www.youtube.com/watch?v=trackBBBB02&list=PLabc";

    private const string Takes = "Search YouTube or paste a link";
    private const string PoppedOut = "Playing in the Popout";

    private static MainWindow Window(string? page = null)
    {
        var main = new MainWindow(new AppSettings());
        if (page is not null) main.SourceAddressChangedForTests(page);
        return main;
    }

    private static TextBox Box(MainWindow main) => (TextBox)main.FindName("UrlBox");

    private static (string Text, string? Hint) Says(MainWindow main) => (Box(main).Text, TextBoxHint.GetText(Box(main)));

    [Theory]
    [InlineData(Video, Video)]
    [InlineData("https://www.youtube.com/results?search_query=lofi", "https://www.youtube.com/results?search_query=lofi")]
    [InlineData("https://accounts.google.com/v3/signin", "https://accounts.google.com/v3/signin")]
    [InlineData("https://music.youtube.com/", "https://music.youtube.com/")]
    [InlineData(Home, "")]
    [InlineData("https://www.youtube.com/?app=desktop", "")]
    [InlineData("about:blank", "")]
    public void The_box_shows_the_open_page_and_an_empty_one_says_what_it_takes(string page, string shown) =>
        StaTestThread.Invoke(() =>
        {
            var main = Window();
            Assert.Equal(("", Takes), Says(main));

            main.SourceAddressChangedForTests(page);
            Assert.Equal((shown, Takes), Says(main));
        });

    [Fact]
    public void While_the_Popout_has_the_video_the_box_is_empty_and_off_and_says_so() => StaTestThread.Invoke(() =>
    {
        var main = Window(Video);

        main.ShowSourcePlaceholder(true);
        Assert.Equal(("", PoppedOut), Says(main));
        Assert.False(Box(main).IsEnabled);

        // The hidden page can still move.
        main.SourceAddressChangedForTests(OtherVideo);
        Assert.Equal(("", PoppedOut), Says(main));

        main.ShowSourcePlaceholder(false);
        Assert.Equal((OtherVideo, Takes), Says(main));
        Assert.True(Box(main).IsEnabled);
    });

    [Theory]
    [InlineData(Video, Video)]
    [InlineData(Home, "")]
    [InlineData(null, "")]   // no page yet: the last session's was never shown
    public void Escape_puts_back_what_the_box_showed(string? page, string shown) => StaTestThread.Invoke(() =>
    {
        var main = Window(page);
        if (page is null) main.SetLastUrlForTests(Channel);
        Box(main).Text = "lofi pla";
        using var source = UiInput.Hidden();

        Assert.True(UiInput.Press(Box(main), Key.Escape, source));

        Assert.Equal((shown, Takes), Says(main));
    });

    // Only an element in a window can hold the keyboard. This one takes the header and is never visible.
    private static HwndSource Keyboarded(MainWindow main)
    {
        var content = (UIElement)main.Content;
        main.Content = null;
        return UiInput.Hidden(content);
    }

    /// <summary>F6, then typing: the box selects what it shows and the text replaces it.</summary>
    private static void Type(MainWindow main, string text, HwndSource source)
    {
        Assert.True(UiInput.Press(main, Key.F6, source));
        Assert.True(Box(main).IsKeyboardFocused);
        UiInput.Type(Box(main), text);
        main.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);   // the text box takes it from its queue
        Assert.Equal(text, Box(main).Text);
    }

    /// <summary>YouTube changes the address by itself: it tidies it after a load, and starts the next video.</summary>
    [Theory]
    [InlineData("https://www.youtube.com/?themeRefresh=1", Home, "", "Open a video first")]
    [InlineData(Video, OtherVideo, OtherVideo, "Pop out the current video")]
    [InlineData(Channel, Video, Video, "Pop out the current video")]
    public void An_address_that_arrives_while_someone_types_leaves_the_box_alone(
        string page, string next, string afterEscape, string popOutTip) => StaTestThread.Invoke(() =>
    {
        var main = Window(page);
        using var source = Keyboarded(main);
        Type(main, "half typed", source);

        main.SourceAddressChangedForTests(next);

        Assert.Equal("half typed", Box(main).Text);
        Assert.Equal("half typed".Length, Box(main).CaretIndex);
        // The page did change, and everything else follows it.
        Assert.Equal(popOutTip, ((Button)main.FindName("PopOutButton")).ToolTip);
        Assert.True(UiInput.Press(Box(main), Key.Escape, source));
        Assert.Equal((afterEscape, Takes), Says(main));
    });

    [Fact]
    public void An_address_still_reaches_a_box_nobody_is_typing_in() => StaTestThread.Invoke(() =>
    {
        var main = Window(Channel);
        using var source = Keyboarded(main);

        // The box has the keyboard and its text is untouched.
        Assert.True(UiInput.Press(main, Key.F6, source));
        main.SourceAddressChangedForTests(Video);
        Assert.Equal(Video, Box(main).Text);
        Assert.Equal(Video, Box(main).SelectedText);   // typing still replaces it

        // Typed and left: the text waits there until the page moves on.
        Type(main, "half typed", source);
        Keyboard.ClearFocus();
        Assert.Equal("half typed", Box(main).Text);
        main.SourceAddressChangedForTests(OtherVideo);
        Assert.Equal(OtherVideo, Box(main).Text);

        // Sent with Enter: the page it opens shows its own address.
        Type(main, "lofi", source);
        Assert.True(UiInput.Press(Box(main), Key.Enter, source));
        Assert.True(Box(main).IsKeyboardFocused);
        const string results = "https://www.youtube.com/results?search_query=lofi";
        main.SourceAddressChangedForTests(results);
        Assert.Equal(results, Box(main).Text);

        // The video moving to the Popout takes the box, typing or not.
        Type(main, "half typed", source);
        main.ShowSourcePlaceholder(true);
        Assert.Equal(("", PoppedOut), Says(main));
        main.ShowSourcePlaceholder(false);
        Assert.Equal((results, Takes), Says(main));
    });

    [Fact]
    public void Text_survives_a_visit_to_another_app() => StaTestThread.Invoke(() =>
    {
        var main = Window(Channel);
        using var source = Keyboarded(main);
        Type(main, "half typed", source);

        RaiseWindowEvent(main, "OnDeactivated");
        Keyboard.ClearFocus();   // the other app has the keyboard, the box keeps its place
        main.SourceAddressChangedForTests(Video);
        Assert.Equal("half typed", Box(main).Text);

        RaiseWindowEvent(main, "OnActivated");
        main.SourceAddressChangedForTests(OtherVideo);   // back, but the keyboard went elsewhere
        Assert.Equal(OtherVideo, Box(main).Text);
    });

    private static void RaiseWindowEvent(MainWindow main, string name) =>
        typeof(Window).GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(main, [EventArgs.Empty]);

    /// <summary>What WebView2 reports about a page on its way.</summary>
    private static void Report<T>(MainWindow main, string handler, Func<string, object?[], object?> answer) =>
        typeof(MainWindow).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(main, [null, StandIn.Under<T>(answer)]);

    /// <summary>Someone sends an address with Enter, and the box keeps the keyboard.</summary>
    private static void Send(MainWindow main, string address, HwndSource source)
    {
        Box(main).Focus();
        Box(main).Text = address;
        Assert.True(UiInput.Press(Box(main), Key.Enter, source));
    }

    [Fact]
    public void Opening_the_open_page_again_puts_its_address_back_in_the_box() => StaTestThread.Invoke(() =>
    {
        var main = Window(Video);
        using var source = Keyboarded(main);
        Send(main, "youtu.be/trackAAAA01", source);

        // Without a new address: the Source was there already.
        Report<CoreWebView2NavigationCompletedEventArgs>(main, "Core_NavigationCompleted",
            (member, _) => member == "get_IsSuccess" ? 1 : null);

        Assert.Equal((Video, Takes), Says(main));
    });

    [Fact]
    public void An_address_that_opens_in_the_browser_instead_leaves_the_open_page_in_the_box() => StaTestThread.Invoke(() =>
    {
        const string elsewhere = "https://example.com/";
        var main = Window(Video);
        using var source = Keyboarded(main);
        Send(main, elsewhere, source);

        var opened = new List<string>();
        var blocked = false;
        var start = ExternalLinks.Start;
        ExternalLinks.Start = opened.Add;
        try
        {
            Report<CoreWebView2NavigationStartingEventArgs>(main, "Core_NavigationStarting", (member, given) =>
            {
                if (member == "set_Cancel") blocked = (int)given[0]! != 0;
                return member == "get_uri" ? elsewhere : null;
            });
        }
        finally
        {
            ExternalLinks.Start = start;
        }

        Assert.Equal((true, elsewhere), (blocked, Assert.Single(opened)));
        Assert.Equal((Video, Takes), Says(main));
    });

    [Theory]
    [InlineData("https://example.com/", true)]
    [InlineData("http://example.com/", true)]
    [InlineData("ms-settings:display", false)]
    [InlineData("file:///example.exe", false)]
    [InlineData(@"\\example\share\example.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("example", false)]
    public void Only_a_web_address_leaves_PiPlay(string address, bool opens) => StaTestThread.Invoke(() =>
    {
        var opened = new List<string>();
        var start = ExternalLinks.Start;
        ExternalLinks.Start = opened.Add;
        try { ExternalLinks.Open(address); }
        finally { ExternalLinks.Start = start; }

        Assert.Equal(opens ? [address] : [], opened);
    });

    [Fact]
    public void F6_and_Enter_work_in_the_box_except_while_the_Popout_has_the_video() => StaTestThread.Invoke(() =>
    {
        var main = Window(Video);
        using var source = UiInput.Hidden();

        Assert.True(UiInput.Press(main, Key.F6, source));
        Assert.Equal(Video, Box(main).SelectedText);
        Box(main).Text = "lofi play";
        Assert.True(UiInput.Press(Box(main), Key.Enter, source));
        Assert.Equal("lofi play", main.PendingUrlForTests);

        main.ShowSourcePlaceholder(true);
        Assert.False(UiInput.Press(main, Key.F6, source));
    });

    [Fact]
    public void A_launch_that_fails_before_the_card_shows_keeps_what_was_typed() => StaTestThread.Invoke(() =>
    {
        var main = Window(Video);
        Box(main).Text = "lofi pla";

        main.ShowSourcePlaceholder(false);   // the rollback's step, with no card up

        Assert.Equal("lofi pla", Box(main).Text);
    });

    [Fact]
    public void Pop_out_video_is_off_with_a_reason_until_the_page_has_a_video() => StaTestThread.Invoke(() =>
    {
        var main = Window(Home);
        var button = (Button)main.FindName("PopOutButton");
        main.SetBrowserReadyForTests(true);

        void Expect(bool on, string tip)
        {
            Assert.Equal((on, tip), (button.IsEnabled, button.ToolTip));
            Assert.Equal("Pop out video", AutomationProperties.GetName(button));
            // Auto and profile launches go by this one; the page has no say in it.
            Assert.True(main.CanStartVideoPopoutForTests);
        }

        Expect(false, "Open a video first");
        Assert.True(ToolTipService.GetShowOnDisabled(button));

        // YouTube moves between pages without loading one.
        main.SourceAddressChangedForTests(Video);
        Expect(true, "Pop out the current video");
        main.SourceAddressChangedForTests(Channel);
        Expect(false, "Open a video first");
        main.SourceAddressChangedForTests(Channel + "/live");
        Expect(true, "Pop out the current video");
    });

    [Fact]
    public void Pop_out_video_never_asks_for_a_video_that_is_open() => StaTestThread.Invoke(() =>
    {
        var main = Window(Video);   // the browser is not ready
        var button = (Button)main.FindName("PopOutButton");

        Assert.False(button.IsEnabled);
        Assert.Equal("Pop out the current video", button.ToolTip);
    });

    [Fact]
    public void Bring_video_back_does_not_depend_on_the_hidden_page() => StaTestThread.Invoke(() =>
    {
        var main = Window(Video);
        var button = (Button)main.FindName("PopOutButton");
        main.SetBrowserReadyForTests(true);
        main.AttachPlayerForTests(new PlayerWindow(null!, Video, false, null, 960, 540));
        main.ShowSourcePlaceholder(true);

        main.SourceAddressChangedForTests(Home);
        Assert.True(button.IsEnabled);
        Assert.Equal("Bring video back", AutomationProperties.GetName(button));

        main.AttachPlayerForTests(null);
        main.BeginReturnForTests();
        main.ShowSourcePlaceholder(false);
        Assert.False(button.IsEnabled);
        main.CompleteReturnForTests();
        Assert.Equal((false, "Open a video first"), (button.IsEnabled, button.ToolTip));
    });
}
