using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// Where the keyboard is in a window after something was switched off, worked, or asked. Real windows, with
/// the keys Windows sends.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class KeyboardPlaceTests : IDisposable
{
    private const string Video = "https://www.youtube.com/watch?v=trackAAAA01";
    private const string Home = "https://www.youtube.com/";

    private static (Window Window, Button First, Button Second) TwoButtons()
    {
        var (first, second) = (new Button { Content = "First" }, new Button { Content = "Second" });
        var window = new Window { Content = new StackPanel { Children = { first, second } } };
        KeyboardPlace.KeepIn(window);
        LiveWindow.Show(window);
        return (window, first, second);
    }

    private static void Switch(UIElement control, bool on)
    {
        control.IsEnabled = on;
        LiveWindow.Settle();
    }

    [Fact]
    public void A_control_that_was_switched_off_gets_the_keyboard_back() => StaTestThread.Invoke(() =>
    {
        var (window, first, second) = TwoButtons();
        first.Focus();
        second.Focus();

        Switch(second, on: false);
        Assert.Same(window, Keyboard.FocusedElement);
        Switch(second, on: true);
        Assert.Same(second, Keyboard.FocusedElement);

        // Every time, and also when it is the group around it that goes off.
        Switch((UIElement)second.Parent, on: false);
        Switch((UIElement)second.Parent, on: true);
        Assert.Same(second, Keyboard.FocusedElement);
    });

    /// <summary>Off just before the dialog opens, or behind it, as when Auto pops out meanwhile.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Also_when_a_dialog_was_open(bool offBefore) => StaTestThread.Invoke(() =>
    {
        var (window, _, second) = TwoButtons();
        second.Focus();

        if (offBefore) second.IsEnabled = false;
        LiveWindow.During(() => Prompt.ShowInfo(window, "Not saved", "Why"), _ =>
        {
            second.IsEnabled = false;
            LiveWindow.Press(Key.Enter);
        });
        Assert.Null(Keyboard.FocusedElement);

        Switch(second, on: true);
        Assert.Same(second, Keyboard.FocusedElement);
    });

    [Fact]
    public void Not_when_the_user_has_gone_on_meanwhile() => StaTestThread.Invoke(() =>
    {
        var (window, first, second) = TwoButtons();
        second.Focus();
        Switch(second, on: false);

        first.Focus();
        Switch(second, on: true);
        Assert.Same(first, Keyboard.FocusedElement);

        // Nor when the user gave the keyboard to the window, as Escape in the address box does.
        second.Focus();
        FocusManager.SetFocusedElement(window, window);   // it would hand the keyboard back to the button
        Keyboard.Focus(window);
        Switch(second, on: false);
        Switch(second, on: true);
        Assert.Same(window, Keyboard.FocusedElement);
    });

    /// <summary>A window of its own inside the window, as the web page is.</summary>
    private sealed class PageWindow : HwndHost
    {
        [DllImport("user32", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowExW(uint style, string type, string? name, uint flags,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);
        [DllImport("user32")] private static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32")] private static extern IntPtr SetFocus(IntPtr window);
        [DllImport("user32")] private static extern IntPtr GetFocus();

        protected override HandleRef BuildWindowCore(HandleRef parent) => new(this,
            CreateWindowExW(0, "EDIT", null, 0x50000000, 0, 0, 40, 20, parent.Handle, 0, 0, 0));

        protected override void DestroyWindowCore(HandleRef window) => DestroyWindow(window.Handle);

        public bool HasTheKeyboard => GetFocus() == Handle;

        public void TakeTheKeyboard()
        {
            SetFocus(Handle);
            LiveWindow.Settle();
        }
    }

    [Fact]
    public void Nor_from_the_web_page() => StaTestThread.Invoke(() =>
    {
        var (window, _, second) = TwoButtons();
        var page = new PageWindow { Width = 40, Height = 20 };
        ((StackPanel)window.Content).Children.Add(page);
        LiveWindow.Settle();
        second.Focus();
        Switch(second, on: false);

        page.TakeTheKeyboard();
        Assert.True(page.HasTheKeyboard);
        Switch(second, on: true);
        Assert.True(page.HasTheKeyboard);
    });

    /// <summary>The main window on a page, with what the app has there and no browser.</summary>
    private static MainWindow MainAt(string address, params Profile[] profiles) => MainAt(address, out _, profiles);

    private static MainWindow MainAt(string address, out StandInPage page, params Profile[] profiles)
    {
        var settings = new AppSettings { LastUrl = address };
        settings.Profiles.AddRange(profiles);
        var main = LiveWindow.Show(new MainWindow(settings));
        App.SharedWebViewEnvironment.EnvironmentForTests =
            (CoreWebView2Environment)RuntimeHelpers.GetUninitializedObject(typeof(CoreWebView2Environment));
        page = new StandInPage
        {
            Address = address,
            Answer = script =>
                script.EndsWith(YouTubeDomBridge.SilenceForPopoutScript, StringComparison.Ordinal) ? "true"
                : script != YouTubeDomBridge.ReadStateScript ? "null"
                : JsonSerializer.Serialize(new
                {
                    documentUrl = address, videoId = "trackAAAA01", currentTime = 60, paused = false, hasPlayed = true, started = true,
                    duration = 635, volume = 0.4, muted = false, playbackRate = 1,
                }),
        };
        page.OpenIn(main.Browser);
        main.SetBrowserReadyForTests(true);
        ((UIElement)main.FindName("RuntimeErrorPanel")).Visibility = Visibility.Collapsed;
        main.SourceAddressChangedForTests(address);
        LiveWindow.Activate(main);
        return main;
    }

    private static T Focus<T>(FrameworkElement scope, string name) where T : UIElement
    {
        var control = (T)scope.FindName(name);
        Assert.True(control.Focus());
        return control;
    }

    /// <summary>Tab to a button in the open dialog, and press it.</summary>
    private static void PressIn(Window dialog, string button)
    {
        Dialogs.Button(dialog, button).Focus();
        LiveWindow.Press(Key.Enter);
    }

    [Fact]
    public void After_a_reset_the_keyboard_is_on_the_Settings_button() => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video);
        var settings = Focus<Button>(main, "SettingsButton");

        LiveWindow.During(() => LiveWindow.Press(Key.Space),
            dialog =>
            {
                ((SettingsWindow)dialog).SelectSettingsTab("privacy");
                PressIn(dialog, PrivacyService.ResetActionLabel);
            },
            question => PressIn(question, PrivacyService.ResetConfirmButton),
            message => LiveWindow.Press(Key.Enter));

        Assert.Same(settings, Keyboard.FocusedElement);
    });

    [Fact]
    public void After_the_browser_data_is_cleared_the_keyboard_is_on_the_Settings_button() => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video);
        var settings = Focus<Button>(main, "SettingsButton");

        main.BeginBrowserDataClearGatesForTests();
        LiveWindow.Settle();
        LiveWindow.During(() => Prompt.ShowInfo(main, PrivacyService.ClearDoneTitle, PrivacyService.ClearDoneBody),
            message => LiveWindow.Press(Key.Enter));
        main.EndBrowserDataClearGatesForTests();

        Assert.Same(settings, Keyboard.FocusedElement);
    });

    [Theory]
    [InlineData("PopOutButton")]
    [InlineData("UrlBox")]   // Auto can start while the user types
    public void After_a_failed_pop_out_the_keyboard_is_where_it_was(string name) => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video);
        var triedToShow = false;
        main.ShowPopout = _ =>
        {
            triedToShow = true;
            throw new InvalidOperationException("No Popout.");
        };
        var control = Focus<UIElement>(main, name);

        LiveWindow.During(() => _ = main.StartVideoPopoutForTests(), message => LiveWindow.Press(Key.Enter));

        Assert.True(triedToShow);
        Assert.True(control.IsEnabled);
        Assert.Same(control, Keyboard.FocusedElement);
    });

    [Fact]
    public Task Replacing_the_Source_during_a_failed_pop_out_leaves_the_old_page_alone() => StaTestThread.Get(async () =>
    {
        var main = MainAt(Video, out var page);
        var button = Focus<Button>(main, "PopOutButton");
        var told = false;
        main.SayNotPoppedOut = (_, _) => told = true;
        main.ShowPopout = _ =>
        {
            page.Answer = _ => null;   // the sound has not come back yet
            throw new InvalidOperationException("No Popout.");
        };

        var launch = main.StartVideoPopoutForTests();
        Assert.False(launch.IsCompleted);
        Assert.False(button.IsEnabled);
        new StandInPage { Address = Video }.OpenIn(main.Browser);

        var calls = new List<string>();
        page.Answer = script => { calls.Add(script); return "true"; };
        page.AnswerNow();
        await launch;

        Assert.Equal([YouTubeDomBridge.BuildApplySoundScript(0.4, false)], calls);
        Assert.False(told);
        Assert.True(button.IsEnabled);
        Assert.Same(button, Keyboard.FocusedElement);
    });

    [Fact]
    public void After_a_delete_that_switches_the_star_off_the_keyboard_is_on_Profiles() => StaTestThread.Invoke(() =>
    {
        // An older profile can hold a page that cannot be saved any more.
        var main = MainAt(Home, new Profile { Name = "Start", Url = Home });
        var star = Focus<Button>(main, "SaveProfileButton");

        LiveWindow.During(() => LiveWindow.Press(Key.Space),
            edit => PressIn(edit, "Delete profile"),
            question => PressIn(question, "Delete"));

        Assert.False(star.IsEnabled);
        Assert.Same(main.FindName("ProfilesButton"), Keyboard.FocusedElement);
    });

    /// <summary>The panel has closed by then, so the button that opens it is the nearest place.</summary>
    [Theory]
    [InlineData(Key.Escape, false)]
    [InlineData(Key.F2, true)]
    public void After_the_profile_panel_the_keyboard_is_on_its_button(Key key, bool edits) => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video, new Profile { Name = "Saved", Url = Video });
        var button = Focus<Button>(main, "ProfilesButton");
        LiveWindow.CloakPopup((UIElement)main.FindName("ProfilePanel"));
        LiveWindow.Press(Key.F4);
        LiveWindow.Press(Key.Home);
        Assert.IsType<ListBoxItem>(Keyboard.FocusedElement);

        LiveWindow.During(() => LiveWindow.Press(key), edits ? [_ => LiveWindow.Press(Key.Escape)] : []);

        Assert.Same(button, Keyboard.FocusedElement);
    });

    /// <summary>The letter as Windows makes it from the key. Text search is WPF's, and rows have no text of their own.</summary>
    [Fact]
    public void A_letter_finds_a_name_in_the_profile_panel() => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video, new Profile { Name = "Bunny", Url = Video }, new Profile { Name = "Sintel", Url = Home });
        Focus<Button>(main, "ProfilesButton");
        var panel = (FrameworkElement)main.FindName("ProfilePanel");
        LiveWindow.CloakPopup(panel);
        LiveWindow.Press(Key.F4);
        var list = (ListBox)panel.FindName("List");
        Assert.Equal("No profile", list.SelectedItem.ToString());

        LiveWindow.Press(Key.S);

        Assert.Equal("Sintel", list.SelectedItem.ToString());
        Assert.True(((UIElement)list.ItemContainerGenerator.ContainerFromIndex(1)).IsKeyboardFocused);
    });

    /// <summary>
    /// The Popout, on a page that is saved. It is never shown, because it would start its browser then, but
    /// it has a handle and can own a dialog.
    /// </summary>
    private static (MainWindow Main, PlayerWindow Popout) WithPopout()
    {
        var main = MainAt(Video, new Profile { Name = "Saved", Url = Video });
        var popout = new PlayerWindow(null!, Video, topmost: true, null, 960, 540);
        _ = new WindowInteropHelper(popout).EnsureHandle();
        main.HostPlayerForTests(popout);
        return (main, popout);
    }

    [Fact]
    public void Resizing_while_the_profile_panel_is_open_returns_focus_to_Profiles() => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video, new Profile { Name = "Saved", Url = Video });
        var button = Focus<Button>(main, "ProfilesButton");
        LiveWindow.CloakPopup((UIElement)main.FindName("ProfilePanel"));
        LiveWindow.Press(Key.F4);
        Assert.IsType<ListBoxItem>(Keyboard.FocusedElement);

        main.Width -= 40;
        LiveWindow.Settle();
        Assert.Same(button, Keyboard.FocusedElement);
    });

    [Theory]
    [InlineData("appearance", "ResetPresetDefaultsButton", "PrivacyTabButton")]
    [InlineData("stage", "StripAutoHideToggle", "FocusedViewCard")]
    public void A_screen_reader_choice_that_removes_the_focused_control_takes_focus(
        string tab, string before, string choice) => StaTestThread.Invoke(() =>
    {
        var settings = LiveWindow.Show(new SettingsWindow(isBrowserReady: true));
        settings.SelectSettingsTab(tab);
        LiveWindow.Settle();
        Focus<UIElement>(settings, before);
        var target = (UIElement)settings.FindName(choice);

        var peer = UIElementAutomationPeer.CreatePeerForElement(target);
        ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)).Select();
        LiveWindow.Settle();
        Assert.Same(target, Keyboard.FocusedElement);
    });

    [Fact]
    public void When_Clear_becomes_unavailable_focus_moves_to_Reset() => StaTestThread.Invoke(() =>
    {
        var settings = LiveWindow.Show(new SettingsWindow(isBrowserReady: true));
        settings.SelectSettingsTab("privacy");
        LiveWindow.Settle();
        Focus<Button>(settings, "ClearBrowserDataButton");

        settings.SetClearBrowserDataAvailability(true, PrivacyService.ClearPopoutBusyHint);
        LiveWindow.Settle();
        Assert.Same(settings.FindName("ResetAppStateButton"), Keyboard.FocusedElement);
    });

    [Theory]
    [InlineData("PlaceholderBringBackButton")]
    [InlineData("PlaceholderShowPopoutButton")]
    [InlineData("PlaceholderSaveProfileButton")]
    [InlineData("ShowPopoutButton")]
    public void After_return_the_keyboard_moves_from_the_removed_button_to_Pop_out_video(string name) => StaTestThread.Invoke(() =>
    {
        var (main, popout) = WithPopout();
        main.ShowSourcePlaceholder(true);
        main.ApplyPopoutActionState(hasPlayer: true);
        LiveWindow.Activate(main);
        Focus<Button>(main, name);

        if (name == "PlaceholderBringBackButton") LiveWindow.Press(Key.Enter);
        else popout.Close();
        LiveWindow.Settle();
        Assert.False(main.HasPlayerForTests);
        Assert.Same(main.FindName("PopOutButton"), Keyboard.FocusedElement);
    });

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Escape)]
    public void A_held_key_returning_to_the_address_box_does_nothing(Key key) => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video);
        var opened = new List<string>();
        new StandInPage { Address = Video, Opens = opened.Add }.OpenIn(main.Browser);
        var box = Focus<TextBox>(main, "UrlBox");
        box.Text = "lofi";
        LiveWindow.Hold(key);
        LiveWindow.Up(key);
        Assert.Empty(opened);
        Assert.Same(box, Keyboard.FocusedElement);

        LiveWindow.Down(Key.Enter);
        LiveWindow.Hold(Key.Enter);
        LiveWindow.Up(Key.Enter);
        Assert.Single(opened);
    });

    [Fact]
    public void Holding_Escape_after_closing_Settings_keeps_the_Popout_expanded() => StandInPopout.Run(p =>
    {
        LiveWindow.Show(p.Window);
        p.Window.WindowState = WindowState.Maximized;
        LiveWindow.Settle();
        Focus<Button>(p.Window, "SettingsButton");
        LiveWindow.During(() => p.Main.OpenSettingsForTests(p.Window), _ => LiveWindow.Down(Key.Escape));

        LiveWindow.Hold(Key.Escape);
        LiveWindow.Up(Key.Escape);
        Assert.Equal(WindowState.Maximized, p.Window.WindowState);
        LiveWindow.Press(Key.Escape);
        Assert.Equal(WindowState.Normal, p.Window.WindowState);
    });

    [Theory]
    [InlineData("Delete", true)]
    [InlineData("Close dialog", false)]
    public void A_confirmation_accepts_only_the_first_queued_UI_Automation_answer(string name, bool expected) =>
        StaTestThread.Invoke(() =>
    {
        var owner = LiveWindow.Show(new Window());
        bool? answer = null;
        Exception? failure = null;
        void OnFailure(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            failure = e.Exception;
            e.Handled = true;
        }
        owner.Dispatcher.UnhandledException += OnFailure;
        try
        {
            LiveWindow.During(() => answer = Prompt.AskConfirm(owner, "Delete profile?", "Delete it?", "Delete"), dialog =>
            {
                var peer = new ButtonAutomationPeer(Dialogs.Button(dialog, name));
                ((IInvokeProvider)peer).Invoke();
                ((IInvokeProvider)peer).Invoke();
            });
        }
        finally { owner.Dispatcher.UnhandledException -= OnFailure; }
        Assert.Null(failure);
        Assert.Equal(expected, answer);
    });

    [Fact]
    public void A_double_click_on_Settings_in_the_Focused_view_opens_it_once() => StaTestThread.Invoke(() =>
    {
        var (_, popout) = WithPopout();

        // The page reports each click by itself, and the second arrives while Settings is open.
        LiveWindow.During(() =>
        {
            popout.HandleFocusedActionForTests("settings");
            popout.HandleFocusedActionForTests("settings");
            LiveWindow.Settle();
        }, settings =>
        {
            Assert.IsType<SettingsWindow>(settings);
            Assert.True(settings.IsActive);
        });
    });

    [Fact]
    public void A_screen_reader_can_press_Settings_again_and_gets_the_open_dialog() => StaTestThread.Invoke(() =>
    {
        var main = MainAt(Video);
        var gear = Focus<Button>(main, "SettingsButton");

        LiveWindow.During(() => LiveWindow.Press(Key.Space), settings =>
        {
            LiveWindow.Activate(main);
            Assert.False(settings.IsActive);
            ((IInvokeProvider)new ButtonAutomationPeer(gear)).Invoke();   // not stopped by the open dialog
            LiveWindow.Settle();
            Assert.True(settings.IsActive);
        });
    });

    [Fact]
    public void A_double_click_on_the_star_in_the_Focused_view_opens_one_dialog() => StaTestThread.Invoke(() =>
    {
        var (_, popout) = WithPopout();

        LiveWindow.During(() =>
        {
            popout.HandleFocusedActionForTests("saveProfile");
            popout.HandleFocusedActionForTests("saveProfile");
            LiveWindow.Settle();
        }, edit => Assert.Equal("Edit profile", edit.Title));

        // A later click asks again.
        LiveWindow.During(() =>
        {
            popout.HandleFocusedActionForTests("saveProfile");
            LiveWindow.Settle();
        }, edit => Assert.Equal("Edit profile", edit.Title));
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        App.SharedWebViewEnvironment.EnvironmentForTests = null;
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
        new SettingsService().Save(new AppSettings());
    });
}
