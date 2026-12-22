using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ProfileDialogsTests
{
    private const string Video = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
    private const string Mix = Video + "&list=RDdQw4w9WgXcQ";

    private static PlacementData Place(int x) => new() { X = x, Y = x, Width = 960, Height = 540 };

    private static AccentSwatchRow Swatches(Window dialog) => Dialogs.All<AccentSwatchRow>(dialog)
        .Single(row => AutomationProperties.GetName(row) == "Color");

    private static void PickSwatch(Window dialog, string name) =>
        Swatches(dialog).VisibleSwatchesForTests
            .Single(s => AutomationProperties.GetName(s) == name).IsChecked = true;

    private static CheckBox? Remember(Window dialog) => Dialogs.All<CheckBox>(dialog).SingleOrDefault();

    private static RadioButton Segment(Window dialog, string name) => Dialogs.Control<RadioButton>(dialog, name);

    private static string[] Selected(Window dialog) => Dialogs.All<RadioButton>(dialog)
        .Where(r => r.IsChecked == true && r.Content is string)
        .Select(r => AutomationProperties.GetName(r)).ToArray();

    // --- Save as profile ---

    [Fact]
    public void Save_shows_what_is_saved_and_offers_the_suggestion() => StaTestThread.Invoke(() =>
    {
        var (dialog, choice) = ProfileDialogs.BuildSave(null, Dialogs.SaveRequest(Mix));

        Assert.Equal("Save as profile", dialog.Title);
        Assert.Contains("Slowdown 24/7 \u2014 lo-fi beats", Dialogs.Texts(dialog));
        Assert.Contains("Mix", Dialogs.Texts(dialog));          // nothing is popped out
        Assert.Equal("Slowdown 24/7", Dialogs.Box(dialog, "Profile name").Text);
        Assert.Equal("#2CAECF", Swatches(dialog).SelectedColor);
        Assert.Null(Remember(dialog));
        Assert.DoesNotContain(Dialogs.All<Button>(dialog), b => AutomationProperties.GetName(b).StartsWith("Update"));

        UiInput.Click(Dialogs.Button(dialog, "Save"));
        Assert.Equal(new SaveProfileChoice(false, "Slowdown 24/7", "#2CAECF", false, false), choice());
    });

    [Fact]
    public void Save_offers_to_remember_the_open_Popout_and_to_update_the_active_profile() => StaTestThread.Invoke(() =>
    {
        var popout = new PopoutSnapshot(true, Place(80));
        var (dialog, choice) = ProfileDialogs.BuildSave(null, Dialogs.SaveRequest(Mix, popout, "Lo-fi mixes"));

        Assert.Contains("Mix \u00B7 Playing in the Popout", Dialogs.Texts(dialog));
        var remember = Remember(dialog)!;
        Assert.True(remember.IsChecked);
        Assert.Equal("Remember this Popout's window and pin", AutomationProperties.GetName(remember));
        Assert.Equal("960 \u00D7 540 at 80, 80 \u00B7 On top", AutomationProperties.GetHelpText(remember));

        PickSwatch(dialog, "No color");
        remember.IsChecked = false;
        UiInput.Click(Dialogs.Button(dialog, "Save"));
        Assert.Equal(new SaveProfileChoice(false, "Slowdown 24/7", null, true, false), choice());

        var update = Dialogs.Button(dialog, "Update \u201CLo-fi mixes\u201D instead");
        Assert.Equal("Keep its name, color and Popout settings. Change only the page.", update.ToolTip);
        UiInput.Click(update);
        Assert.True(choice()!.UpdateInstead);
    });

    [Fact]
    public void Save_stays_open_when_a_taken_name_is_refused() => StaTestThread.Invoke(() =>
    {
        var asked = new List<string>();
        var (dialog, choice) = ProfileDialogs.BuildSave(null, Dialogs.SaveRequest(Video,
            mayUseName: (_, name) => { asked.Add(name); return false; }));
        Dialogs.Box(dialog, "Profile name").Text = "  Taken  ";

        UiInput.Click(Dialogs.Button(dialog, "Save"));

        Assert.Equal(["Taken"], asked);
        Assert.Null(choice());
    });

    [Theory]
    [InlineData(false, 1.0, "960 \u00D7 540 at 80, 80 \u00B7 Not on top")]
    [InlineData(true, 1.5, "640 \u00D7 360 at 53, 53 \u00B7 On top")]
    public void Popout_values_read_in_scaled_units(bool topmost, double scale, string expected)
    {
        var place = Place(80);
        place.DpiScale = scale;
        Assert.Equal(expected, ProfileDialogs.PopoutValues(new PopoutSnapshot(topmost, place)));
        Assert.Equal(topmost ? "On top" : "Not on top",
            ProfileDialogs.PopoutValues(new PopoutSnapshot(topmost, null)));
    }

    // --- Edit profile ---

    [Theory]
    [InlineData(false, false, "Default (Standard)", "Default (off)")]
    [InlineData(true, true, "Default (Focused)", "Default (on)")]
    public void Edit_names_the_global_default_in_each_row(bool focused, bool topmost, string view, string pin) =>
        StaTestThread.Invoke(() =>
        {
            var (dialog, _) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
                new Profile { Name = "A", Url = Video }, defaultFocused: focused, defaultTopmost: topmost));

            Assert.Equal([$"View: {view}", $"Pin: {pin}", "Window: Default"], Selected(dialog));
        });

    [Fact]
    public void Edit_saves_what_the_rows_say() => StaTestThread.Invoke(() =>
    {
        var profile = new Profile
        {
            Name = "A", Url = Video, AccentColor = "#E24A5B", Presentation = "focused", Topmost = true,
            Bounds = Place(300),
        };
        var (dialog, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(profile));
        Assert.Equal(["View: Focused", "Pin: On top", "Window: Its own"], Selected(dialog));
        Assert.Contains("960 \u00D7 540, where you last left it", Dialogs.Texts(dialog));

        UiInput.Click(Dialogs.Button(dialog, "Save"));
        var same = choice()!.Edited!;
        Assert.Equal((profile.Name, profile.Url, profile.AccentColor, profile.Presentation, profile.Topmost),
            (same.Name, same.Url, same.AccentColor, same.Presentation, same.Topmost));
        Assert.Equal(300, same.Bounds!.X);

        Dialogs.Box(dialog, "Profile name").Text = "B";
        Dialogs.Box(dialog, "Profile address").Text = "https://www.youtube.com/@blender";
        PickSwatch(dialog, "No color");
        Dialogs.Pick(Segment(dialog, "View: Standard"));
        Dialogs.Pick(Segment(dialog, "Pin: Not on top"));
        Dialogs.Pick(Segment(dialog, "Window: Default"));
        UiInput.Click(Dialogs.Button(dialog, "Save"));

        var edited = choice()!.Edited!;
        Assert.Equal(("B", "https://www.youtube.com/@blender", (string?)null, "standard", (bool?)false),
            (edited.Name, edited.Url, edited.AccentColor, edited.Presentation, edited.Topmost));
        Assert.Null(edited.Bounds);
    });

    [Theory]
    [InlineData(true, true, 80)]
    [InlineData(false, true, 50)]
    [InlineData(false, false, null)]
    public void Its_own_window_starts_from_the_open_Popout_else_the_default_window(
        bool popoutOpen, bool defaultKnown, int? expected) => StaTestThread.Invoke(() =>
    {
        var (dialog, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = Video },
            openPopout: popoutOpen ? Place(80) : null,
            defaultPlace: defaultKnown ? Place(50) : null));
        var itsOwn = Segment(dialog, "Window: Its own");

        Assert.Equal(expected is not null, itsOwn.IsEnabled);
        Assert.Equal(popoutOpen, Dialogs.All<Button>(dialog).Any(b => b.Content as string == "Use open Popout"));
        if (expected is null)
        {
            Assert.Contains("Pop out a video first", Dialogs.Texts(dialog));
            Assert.Equal("Pop out a video first", itsOwn.ToolTip);
            return;
        }

        Dialogs.Pick(itsOwn);
        UiInput.Click(Dialogs.Button(dialog, "Save"));
        Assert.Equal(expected, choice()!.Edited!.Bounds!.X);
    });

    [Fact]
    public void Use_open_Popout_replaces_the_stored_window() => StaTestThread.Invoke(() =>
    {
        var (dialog, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = Video, Bounds = Place(300) }, openPopout: Place(80)));

        UiInput.Click(Dialogs.Button(dialog, "Use open Popout"));
        UiInput.Click(Dialogs.Button(dialog, "Save"));

        Assert.Equal(80, choice()!.Edited!.Bounds!.X);
    });

    [Fact]
    public void Custom_opens_the_wheel_and_it_starts_open_for_a_custom_color() => StaTestThread.Invoke(() =>
    {
        var previewed = new List<string>();
        var (plain, _) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = Video, AccentColor = "#E24A5B" }, preview: previewed.Add));
        var wheel = Dialogs.All<AccentColorPicker>(plain).Single();
        var custom = Dialogs.Control<ToggleButton>(plain, "Custom color wheel");
        Assert.False(wheel.ShowsSwatches);
        Assert.Equal(Visibility.Collapsed, wheel.Visibility);

        custom.IsChecked = true;
        UiInput.Click(custom);
        Assert.Equal(Visibility.Visible, wheel.Visibility);
        Assert.Empty(previewed);

        wheel.SelectedColor = "#112233";
        Assert.Equal("#112233", Swatches(plain).SelectedColor);
        PickSwatch(plain, "No color");
        Assert.Equal(["#112233", "#3F84C0"], previewed);      // no color shows the app color

        var (kept, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = Video, AccentColor = "#112233" }));
        Assert.Equal(Visibility.Visible, Dialogs.All<AccentColorPicker>(kept).Single().Visibility);
        UiInput.Click(Dialogs.Button(kept, "Save"));
        Assert.Equal("#112233", choice()!.Edited!.AccentColor);
    });

    [Fact]
    public void An_unfinished_wheel_color_cannot_be_saved() => StaTestThread.Invoke(() =>
    {
        var (dialog, _) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = Video, AccentColor = "#112233" }));
        var wheel = Dialogs.All<AccentColorPicker>(dialog).Single();
        var save = Dialogs.Button(dialog, "Save");

        ((TextBox)wheel.FindName("RInput")!).Text = "999";
        Assert.False(save.IsEnabled);

        PickSwatch(dialog, "No color");
        Assert.True(save.IsEnabled);
    });

    [Fact]
    public void A_profile_saved_on_Home_can_still_be_renamed() => StaTestThread.Invoke(() =>
    {
        var (dialog, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = "https://www.youtube.com/" }));
        Dialogs.Box(dialog, "Profile name").Text = "B";

        UiInput.Click(Dialogs.Button(dialog, "Save"));

        Assert.Equal(("B", "https://www.youtube.com/"), (choice()!.Edited!.Name, choice()!.Edited!.Url));
    });

    /// <summary>The order Tab visits them in: the order they are in, which must be the order they are drawn in.</summary>
    [Fact]
    public void Tab_goes_through_the_controls_as_they_are_drawn() => StaTestThread.Invoke(() =>
    {
        var (edit, _) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(new Profile { Name = "A", Url = Video }));
        var order = Dialogs.All<ButtonBase>(edit).ToList();
        var lastSwatch = order.IndexOf(Swatches(edit).VisibleSwatchesForTests[^1]);
        var custom = order.IndexOf(Dialogs.Control<ToggleButton>(edit, "Custom color wheel"));
        Assert.True(lastSwatch < custom, "Custom... is drawn right of the swatches");
        Assert.True(order.IndexOf(Dialogs.Button(edit, "Delete profile")) < order.IndexOf(Dialogs.Button(edit, "Save")));

        var (save, _) = ProfileDialogs.BuildSave(null, Dialogs.SaveRequest(Video, updatable: "Other"));
        var footer = Dialogs.All<ButtonBase>(save).ToList();
        Assert.True(footer.IndexOf(Dialogs.Button(save, "Update \u201COther\u201D instead"))
            < footer.IndexOf(Dialogs.Button(save, "Save")), "Update is drawn left of Save");
    });

    // A key raised on the box ends at the window. WPF's input system also offers it to the default button.
    private static void Enter(Window dialog, string box)
    {
        var target = Dialogs.Box(dialog, box);
        var content = (UIElement)dialog.Content;
        dialog.Content = null;
        using var source = UiInput.Hidden(content);
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.KeyDownEvent, Source = target,
        });
    }

    [Fact]
    public void Enter_saves_a_new_profile() => StaTestThread.Invoke(() =>
    {
        var (dialog, choice) = ProfileDialogs.BuildSave(null, Dialogs.SaveRequest(Video, updatable: "Other"));

        Enter(dialog, "Profile name");

        Assert.Equal(new SaveProfileChoice(false, "Slowdown 24/7", "#2CAECF", false, false), choice());
    });

    [Theory]
    [InlineData("Profile name")]
    [InlineData("Profile address")]
    public void Enter_saves_an_edited_profile(string box) => StaTestThread.Invoke(() =>
    {
        var (dialog, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(new Profile { Name = "A", Url = Video }));

        Enter(dialog, box);

        Assert.Equal("A", choice()?.Edited?.Name);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Delete_asks_first(bool confirmed) => StaTestThread.Invoke(() =>
    {
        var (dialog, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = Video }, confirmDelete: _ => confirmed));
        var delete = Dialogs.Button(dialog, "Delete profile");
        Assert.Equal("Delete\u2026", ((TextBlock)delete.Content).Text);

        UiInput.Click(delete);

        Assert.Equal(confirmed ? new EditProfileChoice(null) : null, choice());
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Each_choice_gets_room_for_its_label_and_Delete_reads(string themeId) => StaTestThread.Invoke(() =>
    {
        var settings = new AppSettings();
        settings.Theme.ThemeId = themeId;
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        try
        {
            var (dialog, _) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
                new Profile { Name = "A", Url = Video }, openPopout: Place(80), defaultFocused: false));
            var content = (FrameworkElement)dialog.Content;
            dialog.Content = null;
            content.Width = 480;
            using var source = UiInput.Hidden(content);

            foreach (var choice in UiInput.Descendants<RadioButton>(content).Where(r => r.Content is string))
            {
                var label = UiInput.Descendants<TextBlock>(choice).Single();
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(label.DesiredSize.Width <= choice.ActualWidth,
                    $"{themeId}: \"{choice.Content}\" needs {label.DesiredSize.Width:0} of {choice.ActualWidth:0}");
            }

            var shown = UiInput.Descendants<TextBlock>(content).Single(t => t.Text == "Delete\u2026");
            var painted = ((SolidColorBrush)shown.Foreground).Color;
            var fill = ((SolidColorBrush)Application.Current.FindResource("SurfaceRaised")).Color;
            var plain = ((SolidColorBrush)Application.Current.FindResource("TextPrimary")).Color;
            Assert.NotEqual(plain, painted);
            Assert.True(painted.R > painted.G && painted.R > painted.B, $"{themeId}: Delete must read as danger");
            Assert.True(ThemeColors.ContrastRatio(painted, fill) >= 4.5);
        }
        finally
        {
            ThemeResourceApplier.Apply(Application.Current.Resources, new AppSettings().Theme);
        }
    });
}
