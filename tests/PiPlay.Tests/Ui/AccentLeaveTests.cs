using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>
/// Every way to leave a color that is only half typed, in the real dialogs. The last whole color stays in
/// force, the field shows it again, and a line says so where the dialog stays open.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class AccentLeaveTests : IDisposable
{
    private const string Whole = "#A78BFB", NothingChanged = "Not a color, so nothing changed.";

    private static T Part<T>(FrameworkElement picker, string name) => (T)picker.FindName(name);

    /// <summary>Types a whole color, which takes effect, and then goes on to something that is none.</summary>
    private static void TypeHalf(AccentColorPicker picker, string field, string text)
    {
        var hex = Part<TextBox>(picker, "HexInput");
        Assert.True(hex.Focus());
        hex.Text = Whole;
        Assert.Equal(Whole, picker.SelectedColor);
        var box = Part<TextBox>(picker, field);
        box.Focus();
        box.Text = text;
        Assert.Equal(Whole, picker.SelectedColor);
    }

    /// <summary>As with the mouse, the control gets the keyboard and then the press.</summary>
    private static void Click(ButtonBase control)
    {
        Assert.True(control.Focus());
        LiveWindow.Press(Key.Space);
    }

    private static void Leave(Window dialog, AccentColorPicker picker, string way)
    {
        switch (way)
        {
            case "Tab": LiveWindow.Press(Key.Tab); break;
            case "Shift+Tab": LiveWindow.Press(Key.Tab, ModifierKeys.Shift); break;
            case "Enter": LiveWindow.Press(Key.Enter); break;
            case "Enter twice": LiveWindow.Press(Key.Enter); LiveWindow.Press(Key.Enter); break;
            case "Escape": LiveWindow.Press(Key.Escape); break;
            case "Alt+F4": dialog.Close(); break;
            case "another field": Part<TextBox>(picker, "GInput").Focus(); break;
            case "the disc": Part<HueDisc>(picker, "HueSatDisc").Focus(); break;
            case "the disc, moved": Part<HueDisc>(picker, "HueSatDisc").Focus(); LiveWindow.Press(Key.Left); break;
            case "the brightness, moved": Part<Slider>(picker, "ValueSlider").Focus(); LiveWindow.Press(Key.Left); break;
            case "another window": LiveWindow.Show(new Window { Content = new TextBox() }); break;
            case var name when dialog.FindName(name) is ButtonBase named: Click(named); break;
            default:
                Click(Dialogs.All<ButtonBase>(dialog).Single(b =>
                    b.IsVisible && (AutomationProperties.GetName(b) == way || b.Content as string == way)));
                break;
        }
        LiveWindow.Settle();
    }

    /// <param name="after">The color in force afterwards, or null for a new one that the way itself makes.</param>
    [Theory]
    [InlineData("Tab", Whole, NothingChanged)]
    [InlineData("Shift+Tab", Whole, NothingChanged)]
    [InlineData("Enter", Whole, NothingChanged)]
    [InlineData("another field", Whole, NothingChanged)]
    [InlineData("the disc", Whole, NothingChanged)]
    [InlineData("StageTabButton", Whole, NothingChanged)]
    [InlineData("CornerStyleRoundChip", Whole, NothingChanged)]
    [InlineData("ThemeSoftGlassPreset", Whole, NothingChanged)]
    [InlineData("the disc, moved", null, "")]
    [InlineData("the brightness, moved", null, "")]
    [InlineData("Cyan", "#2BAED0", "")]
    [InlineData("ResetPresetDefaultsButton", "#2BAED0", "")]
    public void In_Settings_the_last_whole_color_stays_and_a_line_says_so(string way, string? after, string line) =>
        StaTestThread.Invoke(() =>
    {
        foreach (var (field, text) in new[] { ("HexInput", "#A78B"), ("HexInput", "#A78BFG"), ("RInput", ""), ("BInput", "256") })
        {
            var settings = LiveWindow.Show(new SettingsWindow(isBrowserReady: true));
            var picker = (AccentColorPicker)settings.FindName("AccentPicker");
            var previews = new List<string>();
            settings.AccentPreviewChanged += previews.Add;
            settings.ThemePreviewChanged += () =>
            {
                // As the main window does, which changes the surfaces a color has to stand out on.
                ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings { ThemeId = settings.ThemeId });
                previews.Add(settings.AccentColor);
            };
            TypeHalf(picker, field, text);
            previews.Clear();

            Leave(settings, picker, way);

            Assert.Equal(after ?? picker.SelectedColor, settings.AccentColor);
            if (after is null) Assert.NotEqual(Whole, settings.AccentColor);
            Assert.Equal(settings.AccentColor, Part<TextBox>(picker, "HexInput").Text);
            var color = ThemeColors.ParseColor(settings.AccentColor);
            Assert.Equal([$"{color.R}", $"{color.G}", $"{color.B}"],
                new[] { "RInput", "GInput", "BInput" }.Select(f => Part<TextBox>(picker, f).Text));
            Assert.Equal(line, Part<TextBlock>(picker, "NoteText").Text);
            // A corner and a theme are previewed too, still with the whole color.
            var shows = settings.AccentColor != Whole || way is "CornerStyleRoundChip" or "ThemeSoftGlassPreset";
            Assert.Equal(shows ? [settings.AccentColor] : [], previews.Distinct());
            settings.Close();
        }
    });

    [Theory]
    [InlineData("Done", true)]
    [InlineData("Enter twice", true)]
    [InlineData("Cancel", false)]
    [InlineData("CloseButton", false)]
    [InlineData("Escape", false)]
    [InlineData("Alt+F4", false)]
    public void Settings_closes_with_the_last_whole_color_or_with_nothing(string way, bool accepted) =>
        StaTestThread.Invoke(() =>
    {
        var owner = LiveWindow.Show(new Window());
        var dialog = new SettingsWindow(isBrowserReady: true) { Owner = owner };
        bool? answer = null;

        LiveWindow.During(() => answer = dialog.ShowDialog(), opened =>
        {
            var picker = (AccentColorPicker)opened.FindName("AccentPicker");
            TypeHalf(picker, "HexInput", "#A78B");
            Leave(opened, picker, way);
            Assert.False(opened.IsVisible);
        });

        Assert.Equal((accepted, Whole), (answer, dialog.AccentColor));   // without yes nobody reads the color
    });

    [Fact]
    public void Another_window_leaves_the_half_typed_color_alone() => StaTestThread.Invoke(() =>
    {
        var settings = LiveWindow.Show(new SettingsWindow(isBrowserReady: true));
        var picker = (AccentColorPicker)settings.FindName("AccentPicker");
        TypeHalf(picker, "HexInput", "#A78B");

        Leave(settings, picker, "another window");
        LiveWindow.Activate(settings);

        Assert.Same(Part<TextBox>(picker, "HexInput"), Keyboard.FocusedElement);
        Assert.Equal(("#A78B", ""), (Part<TextBox>(picker, "HexInput").Text, Part<TextBlock>(picker, "NoteText").Text));
        LiveWindow.Press(Key.Enter);
        Assert.Equal(Whole, Part<TextBox>(picker, "HexInput").Text);
    });

    /// <summary>A screen reader changes the tab without moving the keyboard first.</summary>
    [Fact]
    public void A_tab_chosen_by_a_screen_reader_takes_the_keyboard_from_what_it_hides() => StaTestThread.Invoke(() =>
    {
        var settings = LiveWindow.Show(new SettingsWindow(isBrowserReady: true));
        var picker = (AccentColorPicker)settings.FindName("AccentPicker");
        var tab = (RadioButton)settings.FindName("PrivacyTabButton");
        TypeHalf(picker, "HexInput", "#A78B");

        ((ISelectionItemProvider)new RadioButtonAutomationPeer(tab)).Select();
        LiveWindow.Settle();

        Assert.Same(tab, Keyboard.FocusedElement);
        settings.SelectSettingsTab("appearance");
        Assert.Equal((Whole, NothingChanged),
            (Part<TextBox>(picker, "HexInput").Text, Part<TextBlock>(picker, "NoteText").Text));
    });

    private static (Window Dialog, AccentColorPicker Wheel, AccentSwatchRow Swatches, Func<EditProfileChoice?> Choice, List<string> Previews)
        Edit(string? color)
    {
        var previews = new List<string>();
        var (dialog, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = "https://www.youtube.com/watch?v=trackAAAA01", AccentColor = color }, preview: previews.Add));
        return (LiveWindow.Show(dialog), Dialogs.All<AccentColorPicker>(dialog).Single(),
            Dialogs.All<AccentSwatchRow>(dialog).First(), choice, previews);   // the wheel has one too, hidden
    }

    [Theory]
    [InlineData("Tab", Whole, Whole, NothingChanged)]
    [InlineData("Enter", Whole, Whole, NothingChanged)]
    [InlineData("Profile name", Whole, Whole, NothingChanged)]
    [InlineData("Custom color wheel", Whole, Whole, NothingChanged)]
    [InlineData("Cyan", "#2BAED0", "#2BAED0", "")]
    [InlineData("No color", null, Whole, "")]
    public void In_Edit_profile_the_last_whole_color_stays_and_a_line_says_so(
        string way, string? after, string inWheel, string line) => StaTestThread.Invoke(() =>
    {
        var (dialog, wheel, swatches, choice, previews) = Edit("#112233");
        TypeHalf(wheel, "HexInput", "#A78B");
        previews.Clear();

        if (way == "Profile name") Dialogs.Box(dialog, way).Focus();
        else Leave(dialog, wheel, way);

        Assert.Equal(after, swatches.SelectedColor);
        Assert.Equal((inWheel, inWheel), (wheel.SelectedColor, Part<TextBox>(wheel, "HexInput").Text));
        Assert.Equal(line, Part<TextBlock>(wheel, "NoteText").Text);
        Assert.Equal(after == Whole ? [] : [after ?? "#3F84C0"], previews.Distinct());   // no color wears the app's

        UiInput.Click(Dialogs.Button(dialog, "Save"));
        Assert.Equal(after, choice()!.Edited!.AccentColor);
        dialog.Close();
    });

    [Fact]
    public void A_profile_without_a_color_has_none_after_a_half_typed_one() => StaTestThread.Invoke(() =>
    {
        var (dialog, wheel, swatches, choice, previews) = Edit(null);
        Click(Dialogs.Control<ToggleButton>(dialog, "Custom color wheel"));
        Assert.True(wheel.IsVisible);
        var hex = Part<TextBox>(wheel, "HexInput");
        hex.Focus();
        hex.Text = "#12";

        LiveWindow.Press(Key.Tab);

        // "The color stays" would be wrong: the one in the wheel is where it starts, not the profile's.
        Assert.Equal(("#3F84C0", NothingChanged), (hex.Text, Part<TextBlock>(wheel, "NoteText").Text));
        Assert.Null(swatches.SelectedColor);

        // The wheel's own color can be picked from the row. Then something has changed.
        Click(UiInput.Descendants<RadioButton>(swatches).Single(s => (string?)s.Tag == "#3F84C0"));
        Assert.Equal(("#3F84C0", ""), (swatches.SelectedColor, Part<TextBlock>(wheel, "NoteText").Text));
        Assert.Equal(["#3F84C0"], previews.Distinct());
        dialog.Close();
    });

    /// <summary>It only changes the state of "Custom...", which is no click, and leaves the keyboard.</summary>
    [Fact]
    public void A_screen_reader_opens_and_folds_the_wheel() => StaTestThread.Invoke(() =>
    {
        var (dialog, wheel, _, _, _) = Edit(null);
        var custom = Dialogs.Control<ToggleButton>(dialog, "Custom color wheel");
        var toggle = (IToggleProvider)new ToggleButtonAutomationPeer(custom);

        toggle.Toggle();
        LiveWindow.Settle();
        Assert.True(wheel.IsVisible);
        TypeHalf(wheel, "HexInput", "#A78B");
        toggle.Toggle();
        LiveWindow.Settle();

        Assert.False(wheel.IsVisible);
        Assert.Same(custom, Keyboard.FocusedElement);
        Assert.Equal(Whole, Part<TextBox>(wheel, "HexInput").Text);
        dialog.Close();
    });

    [Theory]
    [InlineData("Save", Whole)]
    [InlineData("Enter twice", Whole)]
    [InlineData("Cancel", null)]
    [InlineData("Close dialog", null)]
    [InlineData("Escape", null)]
    [InlineData("Alt+F4", null)]
    public void Edit_profile_saves_the_last_whole_color_or_nothing(string way, string? saved) => StaTestThread.Invoke(() =>
    {
        var owner = LiveWindow.Show(new Window());
        EditProfileChoice? choice = null;

        LiveWindow.During(() => choice = ProfileDialogs.AskEdit(owner, Dialogs.EditRequest(
            new Profile { Name = "A", Url = "https://www.youtube.com/watch?v=trackAAAA01", AccentColor = "#112233" })), dialog =>
        {
            var wheel = Dialogs.All<AccentColorPicker>(dialog).Single();
            TypeHalf(wheel, "HexInput", "#A78B");
            Leave(dialog, wheel, way);
            Assert.False(dialog.IsVisible);
        });

        Assert.Equal(saved, choice?.Edited?.AccentColor);
        Assert.Equal(saved is null, choice is null);
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings());
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
    });
}
