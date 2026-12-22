using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>Typing a color, and moving the mark on the disc with the keyboard.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class AccentEntryTests : IDisposable
{
    private const string Start = "#38D996";

    /// <summary>The picker in a window that is never shown, where a field can really hold the keyboard.</summary>
    private sealed class Stage : IDisposable
    {
        public Stage(string color = Start)
        {
            Picker = new AccentColorPicker { SelectedColor = color };
            var panel = new StackPanel();
            panel.Children.Add(Picker);
            panel.Children.Add(Next);
            Source = UiInput.Hidden(panel);
            Picker.Dispatcher.Invoke(static () => { }, DispatcherPriority.Loaded);
            Picker.PreviewColorChanged += Previews.Add;
        }

        public AccentColorPicker Picker { get; }
        public Button Next { get; } = new() { Content = "Next" };
        public HwndSource Source { get; }
        public List<string> Previews { get; } = [];
        public TextBox Field(string name) => (TextBox)Picker.FindName(name)!;
        public HueDisc Disc => (HueDisc)Picker.FindName("HueSatDisc")!;
        public string Note => ((TextBlock)Picker.FindName("NoteText")!).Text;
        public Border Chip => (Border)Picker.FindName("NoteChip")!;

        public TextBox Type(string field, string text)
        {
            var box = Field(field);
            Assert.True(box.Focus());
            box.Text = text;
            return box;
        }

        public void Dispose() => Source.Dispose();
    }

    [Theory]
    [InlineData("HexInput", "#12", "")]
    [InlineData("HexInput", "", "")]
    [InlineData("RInput", "", "")]
    [InlineData("HexInput", "#12G", "“G” is not a hex digit. Use 0 to 9 and A to F.")]
    [InlineData("GInput", "999", "Green goes from 0 to 255.")]
    [InlineData("BInput", "x", "Blue takes digits only.")]
    public void Text_that_is_no_color_leaves_the_last_one_in_force(string field, string text, string note) =>
        StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();

        var box = stage.Type(field, text);

        Assert.Equal(Start, stage.Picker.SelectedColor);
        Assert.Empty(stage.Previews);
        Assert.Equal(note, stage.Note);
        Assert.Equal(text, box.Text);                            // nothing is taken out of the user's hands
        if (note.Length > 0)
            Assert.Equal(Paint("DangerPin"), ((SolidColorBrush)((TextBlock)stage.Picker.FindName("NoteText")!).Foreground).Color);
    });

    [Theory]
    [InlineData("HexInput", "#12", Start)]
    [InlineData("HexInput", "#12G", Start)]
    [InlineData("RInput", "999", "56")]
    [InlineData("GInput", "", "217")]
    public void Leaving_a_field_puts_the_color_in_force_back_and_says_so(string field, string text, string back) =>
        StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        var box = stage.Type(field, text);

        Assert.True(stage.Next.Focus());

        Assert.Equal(back, box.Text);
        Assert.Equal($"The color stays {Start}.", stage.Note);
        Assert.Equal(Start, stage.Picker.SelectedColor);

        stage.Type("RInput", "57");                              // the next edit starts clean
        Assert.Equal("", stage.Note);
    });

    [Fact]
    public void Leaving_a_finished_field_only_tidies_it() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        var box = stage.Type("HexInput", "a78bfa");
        Assert.Equal("a78bfa", box.Text);
        Assert.Equal("#A78BFA", stage.Picker.SelectedColor);

        stage.Next.Focus();

        Assert.Equal(("#A78BFA", ""), (box.Text, stage.Note));
    });

    /// <summary>Someone copies the color from another app, so the window loses the keyboard halfway.</summary>
    [Fact]
    public void Another_window_taking_the_keyboard_leaves_the_text_alone() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        var box = stage.Type("HexInput", "#12");
        var elsewhere = new TextBox();
        using var other = UiInput.Hidden(elsewhere);

        elsewhere.Focus();

        Assert.False(box.IsKeyboardFocused);
        Assert.Equal("#12", box.Text);
    });

    [Fact]
    public void Enter_settles_unfinished_text_before_it_reaches_the_dialog() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        var box = stage.Type("HexInput", "#12AB5");

        Assert.True(UiInput.Press(box, Key.Enter, stage.Source));   // kept from the default button
        Assert.Equal((Start, Start), (box.Text, box.SelectedText));
        Assert.Equal($"The color stays {Start}.", stage.Note);
        Assert.False(UiInput.Press(box, Key.Enter, stage.Source));  // now it is the dialog's

        box.Text = "#12AB56";
        Assert.False(UiInput.Press(box, Key.Enter, stage.Source));
        Assert.Equal("#12AB56", stage.Picker.SelectedColor);
    });

    [Fact]
    public void Done_and_Save_stay_usable_over_a_half_typed_color() => StaTestThread.Invoke(() =>
    {
        var settings = new SettingsWindow(isBrowserReady: true, accentColor: Start);
        var picker = (AccentColorPicker)settings.FindName("AccentPicker")!;
        var done = (Button)settings.FindName("DoneButton")!;
        ((TextBox)picker.FindName("HexInput")!).Text = "#12G";
        foreach (var tab in new[] { "appearance", "stage", "privacy" })
        {
            settings.SelectSettingsTab(tab);
            Assert.True(done.IsEnabled);
        }
        Assert.Equal((Start, false), (settings.AccentColor, settings.AppearanceChanged));

        var (edit, choice) = ProfileDialogs.BuildEdit(null, Dialogs.EditRequest(
            new Profile { Name = "A", Url = "https://www.youtube.com/watch?v=trackAAAA01", AccentColor = "#112233" }));
        var wheel = Dialogs.All<AccentColorPicker>(edit).Single();
        ((TextBox)wheel.FindName("RInput")!).Text = "999";
        var save = Dialogs.Button(edit, "Save");
        Assert.True(save.IsEnabled);
        UiInput.Click(save);
        Assert.Equal("#112233", choice()!.Edited!.AccentColor);
    });

    /// <summary>A line that pushed the page down would take the button away from under a click.</summary>
    [Fact]
    public void The_note_never_moves_what_is_below_it() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        double Below()
        {
            stage.Picker.UpdateLayout();
            return stage.Next.TranslatePoint(default, stage.Picker).Y;
        }

        var before = Below();
        stage.Type("HexInput", "#12G");
        Assert.Equal(before, Below());
        stage.Next.Focus();
        Assert.Equal(before, Below());
        stage.Picker.SelectedColor = "#101010";
        Assert.NotEqual("", stage.Note);
        Assert.Equal(before, Below());
    });

    [Fact]
    public void A_very_dark_color_says_what_is_painted_and_keeps_what_is_stored() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        Assert.Equal(("", Visibility.Collapsed), (stage.Note, stage.Chip.Visibility));

        stage.Type("HexInput", "#202060");

        var painted = AccentInput.Hex(ThemeColors.DeriveAccentSet("#202060", ThemeCatalog.PresetFor("sharp-dark")).Primary);
        Assert.Equal("#202060", stage.Picker.SelectedColor);
        Assert.Equal($"Too dark to stand out, so PiPlay paints it as {painted}.", stage.Note);
        Assert.Equal(painted, AccentInput.Hex(((SolidColorBrush)stage.Chip.Background).Color));
        Assert.Equal(Visibility.Visible, stage.Chip.Visibility);

        stage.Picker.SelectedColor = "#FFFFFF";
        Assert.Equal(("", Visibility.Collapsed), (stage.Note, stage.Chip.Visibility));
    });

    [Fact]
    public void The_painted_color_follows_the_theme() => StaTestThread.Invoke(() =>
    {
        // Only a Window hears that the theme changed.
        var settings = new SettingsWindow(isBrowserReady: true, accentColor: "#202060");
        var note = (TextBlock)((AccentColorPicker)settings.FindName("AccentPicker")!).FindName("NoteText")!;
        foreach (var theme in ThemeCatalog.Presets)
        {
            ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings { ThemeId = theme.Id });
            Assert.Contains(AccentInput.Hex(ThemeColors.DeriveAccentSet("#202060", theme).Primary), note.Text);
        }
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_note_is_readable_in_every_theme(string themeId) => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings { ThemeId = themeId });
        using var stage = new Stage();
        var note = (TextBlock)stage.Picker.FindName("NoteText")!;
        void Reads()
        {
            Assert.NotEqual("", note.Text);
            Assert.InRange(ThemeColors.ContrastRatio(((SolidColorBrush)note.Foreground).Color, Paint("AppBackground")), 4.5, 21);
        }

        stage.Type("HexInput", "#12G");
        Reads();
        stage.Next.Focus();
        Reads();
        stage.Picker.SelectedColor = "#000000";
        Reads();
        Assert.InRange(ThemeColors.ContrastRatio(((SolidColorBrush)stage.Chip.Background).Color, Paint("AppBackground")), 3, 21);
    });

    // --- What a screen reader hears ---

    [Fact]
    public void Typing_is_not_a_stream_of_errors_for_a_screen_reader()
    {
        var heard = new List<string>();
        Stage stage = null!;
        StaTestThread.Invoke(() => stage = new Stage());
        StaTestThread.Invoke(() => StaTestThread.PumpFor(50));   // Loaded
        var window = AutomationElement.FromHandle(StaHandle(stage));
        // From here on as another program: through Windows' own UI Automation.
        void Heard(object sender, AutomationEventArgs e)
        {
            lock (heard) heard.Add(((AutomationElement)sender).Current.Name);
        }
        Automation.AddAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, window, TreeScope.Subtree, Heard);
        try
        {
            void Type(params string[] steps)
            {
                foreach (var step in steps) StaTestThread.Invoke(() => stage.Type("HexInput", step));
            }

            string[] Said(int count)
            {
                for (var i = 0; i < 100; i++)
                {
                    lock (heard)
                        if (heard.Count >= count) break;
                    Thread.Sleep(20);
                }
                Thread.Sleep(200);                               // and nothing after it
                lock (heard)
                {
                    var said = heard.ToArray();
                    heard.Clear();
                    return said;
                }
            }

            // Windows can hand one announcement to this listener more than once. Count how often.
            StaTestThread.Invoke(() => Prompt.Announce((TextBlock)stage.Picker.FindName("NoteText")!));
            var copies = Said(1).Length;
            Assert.NotEqual(0, copies);
            void Hears(string start) => Assert.All(Said(copies) is var said && said.Length == copies ? said
                : throw new Xunit.Sdk.XunitException($"{said.Length / (double)copies} announcements: {string.Join(" | ", said)}"),
                line => Assert.StartsWith(start, line));

            Type("", "#", "#4", "#40", "#40C", "#40C0", "#40C0F", "#40C0FF");
            Assert.Empty(Said(0));

            Type("#40C0F", "#40C0FG", "#40C0FG1", "#40C0FG12");
            Hears("“G” is not a hex digit.");

            StaTestThread.Invoke(() => stage.Next.Focus());
            Hears("The color stays #40C0FF.");

            // Down to black by the brightness slider: the painted color changes on the way, the news does not.
            StaTestThread.Invoke(() =>
            {
                for (var v = 0.3; v > 0; v -= 0.05) ((Slider)stage.Picker.FindName("ValueSlider")!).Value = v;
            });
            Hears("Too dark to stand out");
        }
        finally
        {
            Automation.RemoveAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, window, Heard);
            StaTestThread.Invoke(stage.Dispose);
        }

        static IntPtr StaHandle(Stage stage)
        {
            IntPtr handle = default;
            StaTestThread.Invoke(() => handle = stage.Source.Handle);
            return handle;
        }
    }

    // --- The disc ---

    [Fact]
    public void Arrow_keys_move_the_mark_on_the_disc() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage("#FFFFFF");                  // the middle
        var thumb = (UIElement)stage.Picker.FindName("HueSatThumb")!;
        (double X, double Y) Mark() => (Canvas.GetLeft(thumb), Canvas.GetTop(thumb));
        Assert.True(stage.Disc.Focus());

        foreach (var (key, dx, dy) in new[] { (Key.Right, 1, 0), (Key.Down, 0, 1), (Key.Left, -1, 0), (Key.Up, 0, -1) })
        {
            var before = Mark();
            Assert.True(UiInput.Press(stage.Disc, key, stage.Source));
            Assert.Equal(dx * 0.02 * 74, Mark().X - before.X, 6);
            Assert.Equal(dy * 0.02 * 74, Mark().Y - before.Y, 6);
        }

        for (var i = 0; i < 60; i++) UiInput.Press(stage.Disc, Key.Right, stage.Source);
        Assert.Equal("#FF0000", stage.Picker.SelectedColor);     // red is at the right, and the rim holds
        Assert.Equal("#FF0000", stage.Previews[^1]);
        Assert.False(UiInput.Press(stage.Disc, Key.Tab, stage.Source));
    });

    [Fact]
    public void The_mark_moves_on_black_too() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage("#000000");
        var thumb = (UIElement)stage.Picker.FindName("HueSatThumb")!;
        var before = Canvas.GetLeft(thumb);

        UiInput.Press(stage.Disc, Key.Right, stage.Source);

        Assert.True(Canvas.GetLeft(thumb) > before);
        Assert.Equal("#000000", stage.Picker.SelectedColor);
    });

    [Fact]
    public void The_disc_is_the_first_stop_and_shows_that_it_has_the_keyboard() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        var ring = (System.Windows.Shapes.Ellipse)stage.Picker.FindName("HueSatFocus")!;
        Assert.Equal(Visibility.Hidden, ring.Visibility);

        stage.Picker.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));

        Assert.Same(stage.Disc, Keyboard.FocusedElement);
        Assert.Equal(Visibility.Visible, ring.Visibility);
        Assert.Equal(Paint("TextPrimary"), ((SolidColorBrush)ring.Stroke).Color);
        var order = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            order.Add(AutomationProperties.GetName((DependencyObject)Keyboard.FocusedElement));
        }
        Assert.Equal(["Accent brightness", "Red channel", "Green channel", "Blue channel", "Hex accent color",
            "Custom color"], order);
    });

    [Fact]
    public void A_click_on_the_disc_gives_it_the_keyboard() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage();
        stage.Type("HexInput", "#12");

        stage.Disc.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
        });
        stage.Disc.ReleaseMouseCapture();

        Assert.Same(stage.Disc, Keyboard.FocusedElement);
        Assert.NotEqual("#12", stage.Field("HexInput").Text);
    });

    [Fact]
    public void A_screen_reader_hears_the_disc_by_name_and_value()
    {
        Stage stage = null!;
        IntPtr handle = default;
        StaTestThread.Invoke(() =>
        {
            stage = new Stage("#FF0000");
            handle = stage.Source.Handle;
        });
        try
        {
            var disc = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "Accent hue and saturation"));
            Assert.Equal(ControlType.Slider, disc.Current.ControlType);
            Assert.True(disc.Current.IsKeyboardFocusable);
            var value = (ValuePattern)disc.GetCurrentPattern(ValuePattern.Pattern);
            Assert.Equal("Hue 0 degrees, saturation 100 percent", value.Current.Value);

            StaTestThread.Invoke(() => UiInput.Press(stage.Disc, Key.Left, stage.Source));
            Assert.Equal("Hue 0 degrees, saturation 98 percent", value.Current.Value);
        }
        finally
        {
            StaTestThread.Invoke(stage.Dispose);
        }
    }

    private static Color Paint(string key) => ((SolidColorBrush)Application.Current.Resources[key]).Color;

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings());
        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { w.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
