using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Controls;
using PiPlay.Services;

/// <summary>Beside the real page: where the keyboard is in every dialog and after it, a press by the mouse, and a color that is only half typed.</summary>
internal static partial class Program
{
    static string Here() => Keyboard.FocusedElement switch { FrameworkElement f when AutomationProperties.GetName(f) is { Length: > 0 } name => name, ContentControl { Content: string label } => label, _ => Focused() };
    static Window[] Dialogs() => [.. Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && w is not MainWindow and not PlayerWindow)];
    static async Task<bool> DialogsOpen(int count, int ms = 5_000) { var so = await Until(() => Dialogs().Length == count, ms); await Task.Delay(250); return so; }
    static IEnumerable<Button> Buttons(DependencyObject o) { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is Button b) yield return b; foreach (var n in Buttons(c)) yield return n; } }

    static async Task ControlsScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true; await Task.Delay(2500);
        var gear = Named<Button>("SettingsButton"); var star = Named<Button>("SaveProfileButton"); var before = Look();

        browser.Focus(); await Task.Delay(200); await Click(gear); await DialogsOpen(1); if (Dialog() is not SettingsWindow d) { Check("the gear opens Settings", false); return; }
        T F<T>(string n) where T : class => (T)d.FindName(n);
        Check("Settings starts on its tab, also from the page", Here() == "Appearance", Here());

        // A press by the mouse, let go beside the button.
        var cancel = F<Button>("CancelButton"); var middle = cancel.PointToScreen(new Point(cancel.ActualWidth / 2, cancel.ActualHeight / 2)); Native.POINT At(double up) => new() { X = (int)middle.X, Y = (int)(middle.Y - up) };
        await Mouse(At(0), 0x200, 0, false); Check("a hovered button is not pressed", !PressLook.GetIsDown(cancel)); await Mouse(At(0), 0x201, 1, true); Check("it looks pressed while the mouse holds it", PressLook.GetIsDown(cancel));
        await Mouse(At(200), 0x200, 1, true); Check("not once the pointer has slid off", !PressLook.GetIsDown(cancel)); await Mouse(At(0), 0x200, 1, true); Check("again when it comes back", PressLook.GetIsDown(cancel));
        await Mouse(At(200), 0x200, 1, true); await Mouse(At(200), 0x202, 0, false); Check("letting go beside it does nothing and leaves nothing pressed", d.IsVisible && !PressLook.GetIsDown(cancel));

        // A color, typed.
        var picker = F<AccentColorPicker>("AccentPicker"); var hex = (TextBox)picker.FindName("HexInput"); string Note() => ((TextBlock)picker.FindName("NoteText")).Text;
        await Click(hex); hex.SelectAll(); await Type("#A78BFB"); await Until(() => Look() != before, 1_000); var whole = Look(); Check("a typed color shows at once", whole != before && picker.SelectedColor == "#A78BFB", whole);
        hex.SelectAll(); await Type("#A78B"); await Task.Delay(200); Check("half a color changes nothing, says nothing and leaves Done on", Look() == whole && Note() == "" && F<Button>("DoneButton").IsEnabled, Note());
        await Type("G"); Check("a wrong digit is named", Note().Contains("G"), Note()); Shot("controls-mistake", d);
        await Click(F<RadioButton>("StageTabButton")); await Click(F<RadioButton>("AppearanceTabButton")); await Task.Delay(200);
        Check("another tab puts the color back into the field", hex.Text == "#A78BFB" && Look() == whole && Note().Length > 0, $"{hex.Text}; {Note()}"); Shot("controls-left", d);

        await Click(F<RadioButton>("PrivacyTabButton"));
        foreach (var name in new[] { "ResetAppStateButton", "ClearBrowserDataButton" })
        {
            var asks = F<Button>(name); await Click(asks); await DialogsOpen(2); Check($"{name}: the question starts on Cancel", Dialogs().Length == 2 && Here() == "Cancel", Here());
            await Press(Key.Escape); await DialogsOpen(1); Check("after no the keyboard is on the button that asked", asks.IsKeyboardFocused, Here());
        }
        await Press(Key.Escape); Check("Escape closes Settings", await DialogsOpen(0)); Check("the keyboard is on the gear, and the look as before", gear.IsKeyboardFocused && Look() == before, $"{Here()}; {Look()}");

        await Hold(Key.Enter, 8); await Task.Delay(400); Check("Enter held on the gear opens Settings and leaves it open", Dialogs() is [SettingsWindow], Dialogs().Length); await Press(Key.Escape); await DialogsOpen(0);

        star.Focus(); await Press(Key.Enter); await DialogsOpen(1); Check("the star opens Edit profile, in the name", Dialog()?.Title == "Edit profile" && Here() == "Profile name", $"{Dialog()?.Title}; {Here()}");
        if (Dialog() is { } edit)
        {
            Shot("controls-edit", edit); var delete = Buttons(edit).First(b => AutomationProperties.GetName(b) == "Delete profile"); await Click(delete); await DialogsOpen(2); Check("Delete asks, on Cancel", Here() == "Cancel", Here()); Shot("controls-question", Dialogs()[^1]);
            await Press(Key.Enter); await DialogsOpen(1); Check("Enter means no, and the keyboard is on Delete", delete.IsKeyboardFocused && Settings.Profiles.Count == 3, Here());
            await Press(Key.Escape); await DialogsOpen(0); Check("the keyboard is back on the star", star.IsKeyboardFocused, Here());
        }

        // All the way. The gear is off until the last message has gone. The data folder is this run's own.
        async Task Carry(string button, string yes, string done)
        {
            gear.Focus(); await Press(Key.Enter); await DialogsOpen(1); if (Dialog() is not SettingsWindow s) { Check("Settings opens", false); return; }
            s.SelectSettingsTab("privacy"); await Task.Delay(150); await Click((Button)s.FindName(button)); await DialogsOpen(2); await Click(Buttons(Dialogs()[^1]).First(b => Equals(b.Content, yes)));
            Check($"\"{done}\" comes, with the keyboard on OK", await Until(() => Dialogs() is [var box] && box.Title == done, 45_000) && await Until(() => Here() == "OK", 2_000), $"{Dialogs().FirstOrDefault()?.Title}; {Here()}");
            await Press(Key.Enter); await DialogsOpen(0); Check("and then it is on the gear", gear.IsKeyboardFocused, $"{Here()}, gear on: {gear.IsEnabled}");
        }
        await Carry("ResetAppStateButton", PrivacyService.ResetConfirmButton, PrivacyService.ResetDoneTitle);
        await Carry("ClearBrowserDataButton", PrivacyService.ClearConfirmButton, PrivacyService.ClearDoneTitle);
    }
}
