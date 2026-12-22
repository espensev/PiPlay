using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// The keyboard in every dialog, in real windows and with the keys Windows sends: where it starts, where Tab
/// takes it, what Enter and Escape do, and where it is once the dialog has closed.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class DialogKeyboardTests : IDisposable
{
    private const string Page = "https://www.youtube.com/watch?v=trackAAAA01";
    private const string ResetDefaults =
        "Reset to theme defaults: accent, intensity, corners, hide delay, top-bar auto-hide and opacity";
    private static readonly PlacementData Place = new() { X = 80, Y = 80, Width = 960, Height = 540, DpiScale = 1 };

    /// <summary>Every dialog, by name, and what it answers.</summary>
    private static object? Ask(string dialog, Window owner) => dialog switch
    {
        "delete?" => Prompt.AskConfirm(owner, "Delete profile?", "Delete it?", "Delete", danger: true),
        "replace?" => Prompt.AskConfirm(owner, "Replace profile?", "Replace it?", "Replace"),
        "message" => Tell(owner),
        "save" => ProfileDialogs.AskSave(owner,
            Dialogs.SaveRequest(Page, new PopoutSnapshot(true, Place), updatable: "Lofi")),
        "edit" => ProfileDialogs.AskEdit(owner,
            Dialogs.EditRequest(new Profile { Name = "Lofi", Url = Page }, openPopout: Place)),
        "settings" => new SettingsWindow(isBrowserReady: true) { Owner = owner }.ShowDialog(),
        _ => throw new ArgumentOutOfRangeException(nameof(dialog)),
    };

    private static object? Tell(Window owner)
    {
        Prompt.ShowInfo(owner, "Not saved", "PiPlay couldn't write settings.json.");
        return null;
    }

    /// <summary>
    /// Presses Enter on a button that opens the dialog, drives what opens, and returns the answer. The key
    /// comes up again in the dialog, unless the test holds it.
    /// </summary>
    private static object? Open(string dialog, Action<Window> drive, Action<Window>? question = null, bool held = false)
    {
        object? answer = null;
        var opener = new Button { Content = "Opener" };
        var owner = LiveWindow.Show(new Window { Content = opener });
        opener.Click += (_, _) => answer = Ask(dialog, owner);
        opener.Focus();
        void Drive(Window opened)
        {
            if (!held) LiveWindow.Up(Key.Enter);
            drive(opened);
        }
        LiveWindow.During(() => LiveWindow.Down(Key.Enter), question is null ? [Drive] : [Drive, question]);
        LiveWindow.Up(Key.Enter);
        Assert.Equal("Opener", Here());   // whatever closed it, the keyboard is back
        owner.Close();
        return answer;
    }

    private static string Here() => Keyboard.FocusedElement switch
    {
        null => "nobody",
        Window window => $"the window, {window.Title}",
        FrameworkElement at when AutomationProperties.GetName(at) is { Length: > 0 } name => name,
        ContentControl { Content: string label } => label,
        var other => other.ToString()!,
    };

    /// <summary>Tab from the start until it is back there.</summary>
    private static List<string> Walk()
    {
        var places = new List<string> { Here() };
        for (LiveWindow.Press(Key.Tab); !places.Contains(Here()); LiveWindow.Press(Key.Tab)) places.Add(Here());
        Assert.Equal(places[0], Here());
        LiveWindow.Press(Key.Tab, ModifierKeys.Shift);
        Assert.Equal(places[^1], Here());
        return places;
    }

    [Theory]
    [InlineData("delete?", "Cancel", "Close dialog", "Delete")]
    [InlineData("replace?", "Cancel", "Close dialog", "Replace")]
    [InlineData("message", "OK", "Close dialog")]
    [InlineData("save", "Profile name", "Custom color", "Remember this Popout's window and pin",
        "Update \u201CLofi\u201D instead", "Save", "Cancel", "Close dialog")]
    [InlineData("edit", "Profile name", "Profile address", "No color", "Custom color wheel", "View: Default (Standard)",
        "Pin: Default (off)", "Window: Default", "Use open Popout", "Delete profile", "Save", "Cancel", "Close dialog")]
    [InlineData("settings", "Appearance", "Sharp Dark, Solid, tight corners", "Accent hue and saturation",
        "Accent brightness", "Red channel", "Green channel", "Blue channel", "Hex accent color", "Cyan",
        "Accent intensity", "Corners follow theme", ResetDefaults, "Done", "Cancel", "Close settings")]
    public void A_dialog_starts_on_a_control_and_Tab_goes_down_it_to_the_footer_and_then_to_the_close_button(
        string dialog, params string[] order) => StaTestThread.Invoke(() =>
        Open(dialog, _ => Assert.Equal(order, Walk())));

    [Theory]
    [InlineData("delete?")]
    [InlineData("replace?")]
    public void Enter_answers_a_question_with_no_until_the_keyboard_is_on_yes(string question) => StaTestThread.Invoke(() =>
    {
        Assert.Equal(false, Open(question, _ => LiveWindow.Press(Key.Enter)));
        Assert.Equal(false, Open(question, _ => LiveWindow.Press(Key.Space)));
        Assert.Equal(false, Open(question, _ => LiveWindow.Press(Key.Escape)));
        Assert.Equal(true, Open(question, _ =>
        {
            LiveWindow.Press(Key.Tab, ModifierKeys.Shift);
            LiveWindow.Press(Key.Enter);
        }));
    });

    /// <summary>Open checks each time that the keyboard is back on the button that opened it.</summary>
    [Theory]
    [InlineData("delete?")]
    [InlineData("message")]
    [InlineData("save")]
    [InlineData("edit")]
    [InlineData("settings")]
    public void Every_way_out_that_is_not_yes_answers_nothing(string dialog) => StaTestThread.Invoke(() =>
    {
        static ButtonBase Button(Window opened, params string[] names) => UiInput.Descendants<ButtonBase>(opened)
            .Single(b => names.Contains(AutomationProperties.GetName(b)) || names.Contains(b.Content as string));

        Action<Window>[] ways =
        [
            _ => LiveWindow.Press(Key.Escape),
            opened => opened.Close(),   // Alt+F4
            opened => PressSpaceOn(Button(opened, "Close dialog", "Close settings")),
            opened => PressSpaceOn(Button(opened, "Cancel", "OK")),
        ];
        foreach (var way in ways)
            Assert.True(Open(dialog, opened =>
            {
                way(opened);
                Assert.False(opened.IsVisible);
            }) is null or false);
    });

    private static void PressSpaceOn(UIElement button)
    {
        Assert.True(button.Focus());
        LiveWindow.Press(Key.Space);
    }

    [Theory]
    [InlineData("delete?")]
    [InlineData("message")]
    [InlineData("save")]
    [InlineData("edit")]
    [InlineData("settings")]
    public void The_Enter_that_opened_a_dialog_does_nothing_in_it_however_long_it_is_held(string dialog) =>
        StaTestThread.Invoke(() => Open(dialog, opened =>
        {
            LiveWindow.Hold(Key.Enter);
            Assert.True(opened.IsVisible);

            LiveWindow.Up(Key.Enter);
            LiveWindow.Press(Key.Enter);
            Assert.False(opened.IsVisible);
        }, held: true));

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public void One_press_is_one_click_however_long_it_is_held(Key key) => StaTestThread.Invoke(() =>
    {
        var clicks = 0;
        var button = new Button { Content = "Opener" };
        button.Click += (_, _) => clicks++;
        LiveWindow.Show(new Window { Content = button });
        button.Focus();

        LiveWindow.Down(key);
        LiveWindow.Hold(key);
        LiveWindow.Up(key);
        Assert.Equal(1, clicks);

        // Held since before the button had the keyboard, as after an Enter that closed a dialog.
        LiveWindow.Hold(key);
        LiveWindow.Up(key);
        Assert.Equal(1, clicks);
    });

    [Fact]
    public void A_new_press_counts_when_the_last_one_came_up_in_another_program() => StaTestThread.Invoke(() =>
    {
        // WPF calls the second one a repeat, because it never saw the key come up.
        Assert.IsType<SaveProfileChoice>(Open("save", _ => LiveWindow.Down(Key.Enter), held: true));

        var clicks = 0;
        var button = new Button { Content = "Opener" };
        button.Click += (_, _) => clicks++;
        LiveWindow.Show(new Window { Content = button });
        button.Focus();
        LiveWindow.Down(Key.Enter);
        LiveWindow.Down(Key.Enter);
        Assert.Equal(2, clicks);
        LiveWindow.Up(Key.Enter);
    });

    private static Button OnPrivacy(Window settings, string button)
    {
        ((SettingsWindow)settings).SelectSettingsTab("privacy");
        var asks = (Button)settings.FindName(button);
        asks.Focus();
        return asks;
    }

    [Fact]
    public void Escape_leaves_one_dialog_at_a_time_however_long_it_is_held() => StaTestThread.Invoke(() =>
        Open("settings", settings =>
        {
            OnPrivacy(settings, "ResetAppStateButton");
            LiveWindow.Press(Key.Space);
            LiveWindow.Hold(Key.Escape);
            Assert.True(settings.IsVisible);   // closing it would throw away what was tried in it

            LiveWindow.Up(Key.Escape);
            LiveWindow.Press(Key.Escape);
            Assert.False(settings.IsVisible);
        }, question => LiveWindow.Down(Key.Escape)));

    [Theory]
    [InlineData("ResetAppStateButton")]
    [InlineData("ClearBrowserDataButton")]
    public void After_no_in_Settings_the_keyboard_is_on_the_button_that_asked(string button) => StaTestThread.Invoke(() =>
        Open("settings", settings =>
        {
            var asks = OnPrivacy(settings, button);
            LiveWindow.Press(Key.Space);
            Assert.Same(asks, Keyboard.FocusedElement);
        }, question => LiveWindow.Press(Key.Escape)));

    [Fact]
    public void A_screen_reader_that_presses_twice_gets_one_question() => StaTestThread.Invoke(() =>
        Open("settings", settings =>
        {
            var press = (IInvokeProvider)new ButtonAutomationPeer(OnPrivacy(settings, "ResetAppStateButton"));
            press.Invoke();
            press.Invoke();
            LiveWindow.Settle();
        }, question => LiveWindow.Press(Key.Escape)));

    [Fact]
    public void Clear_switched_off_behind_its_question_leaves_the_keyboard_on_the_button_above() => StaTestThread.Invoke(() =>
        Open("settings", settings =>
        {
            OnPrivacy(settings, "ClearBrowserDataButton");
            LiveWindow.Press(Key.Space);
            Assert.Same(settings.FindName("ResetAppStateButton"), Keyboard.FocusedElement);
        }, question =>
        {
            ((SettingsWindow)question.Owner).SetClearBrowserDataAvailability(true, PrivacyService.ClearPopoutBusyHint);
            LiveWindow.Press(Key.Escape);
        }));

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
    });
}
