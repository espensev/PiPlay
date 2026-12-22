using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>What the shared styles paint once a control is realized, not what their setters say.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SharedControlTests
{
    public static TheoryData<string, string> FilledButtons()
    {
        var data = new TheoryData<string, string>();
        foreach (var preset in ThemeCatalog.Presets)
            foreach (var style in new[] { "AccentButton", "DangerButton" })
                data.Add(preset.Id, style);
        return data;
    }

    [Theory]
    [MemberData(nameof(FilledButtons))]
    public void A_filled_buttons_plain_text_label_is_readable_in_every_state(string themeId, string style) =>
        StaTestThread.Invoke(() =>
        {
            foreach (var state in new[] { "ready", "hover", "pressed", "disabled" })
            {
                // Plain text: WPF builds the TextBlock itself, which is where the app-wide style got in.
                var button = new Button { Content = "Save", IsEnabled = state != "disabled", Style = Shared<Style>(style) };
                Realize(button, themeId);
                if (state is "hover" or "pressed") Force(button, typeof(UIElement), "IsMouseOverPropertyKey");
                if (state == "pressed") Force(button, typeof(ButtonBase), "IsPressedPropertyKey");

                var label = Assert.Single(Descendants(button).OfType<TextBlock>());
                var fill = Descendants(button).OfType<Border>().First();
                var ratio = ThemeColors.ContrastRatio(ColorOf(label.Foreground), ColorOf(fill.Background));
                Assert.True(ratio >= 4.5, $"{themeId} {style} {state}: {ratio:0.00}:1");

                // Fading the button or its frame blends both into what is behind and undoes the ratio.
                for (DependencyObject e = label; e != button; e = VisualTreeHelper.GetParent(e))
                    Assert.Equal(1.0, ((UIElement)e).Opacity);
                Assert.Equal(1.0, button.Opacity);
            }
        });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void A_text_boxs_words_start_one_padding_in_and_its_hint_sits_in_the_same_place(string themeId) =>
        StaTestThread.Invoke(() =>
        {
            var box = new TextBox { Style = Shared<Style>("DarkTextBox"), Text = "youtube" };
            TextBoxHint.SetText(box, "Search YouTube or paste a link");
            Realize(box, themeId);

            var hint = Descendants(box).OfType<TextBlock>().Single(t => t.Name == "hint");
            var start = box.GetRectFromCharacterIndex(0).X;
            // WPF itself adds 2 DIP in front of the first letter.
            Assert.Equal(box.BorderThickness.Left + box.Padding.Left + 2, start, precision: 1);
            Assert.Equal(Visibility.Collapsed, hint.Visibility);

            box.Text = "";
            box.UpdateLayout();
            Assert.Equal(Visibility.Visible, hint.Visibility);
            Assert.Equal("Search YouTube or paste a link", hint.Text);
            Assert.Equal(start, hint.TranslatePoint(new Point(0, 0), box).X, precision: 1);
        });

    [Fact]
    public void A_line_icon_follows_the_text_color_of_its_button() => StaTestThread.Invoke(() =>
    {
        var icon = new LineIcon { Data = AppIcons.Star };
        var button = new Button { Content = icon, Style = Shared<Style>("AccentButton") };
        Realize(button, "sharp-dark");
        Assert.Equal(ColorOf(button.Foreground), ColorOf(icon.Foreground));

        button.IsEnabled = false;
        Assert.Equal(ColorOf((Brush)button.FindResource("TextSecondary")), ColorOf(icon.Foreground));
        Assert.Equal(new Size(18, 18), icon.DesiredSize);
    });

    [Fact]
    public void A_swatch_row_marks_the_current_color_and_reports_only_what_the_user_picks() => StaTestThread.Invoke(() =>
    {
        var row = new AccentSwatchRow { AllowsNone = true };
        Realize(row, "sharp-dark");
        var picks = 0;
        row.ColorPicked += (_, _) => picks++;

        Assert.Equal(1 + ThemeCatalog.AccentOptions.Count, row.VisibleSwatchesForTests.Count);
        Assert.Equal("No color", Marked(row).ToolTip.ToString()![..8]);

        var green = ThemeCatalog.AccentOptions[4];
        row.SelectedColor = green.HexColor.ToLowerInvariant();
        Assert.Equal(green.HexColor, Marked(row).Tag);

        // A color from the wheel is shown as itself rather than as nothing chosen.
        row.SelectedColor = "#123456";
        Assert.Equal("#123456", Marked(row).Tag);
        Assert.Equal(2 + ThemeCatalog.AccentOptions.Count, row.VisibleSwatchesForTests.Count);
        Assert.Equal(0, picks);

        row.VisibleSwatchesForTests[0].IsChecked = true;
        Assert.Null(row.SelectedColor);
        row.VisibleSwatchesForTests[1].IsChecked = true;
        Assert.Equal(ThemeCatalog.AccentOptions[0].HexColor, row.SelectedColor);
        Assert.Equal(2, picks);

        // Your own color is still there to go back to.
        row.VisibleSwatchesForTests[^1].IsChecked = true;
        Assert.Equal("#123456", row.SelectedColor);
    });

    [Fact]
    public void Swatches_wrap_instead_of_running_out_of_a_narrow_dialog() => StaTestThread.Invoke(() =>
    {
        // The width the Edit profile dialog leaves the picker once its body scrolls.
        var picker = new AccentColorPicker { SelectedColor = "#123456", Width = 430 };
        Realize(picker, "sharp-dark", height: 400);
        var row = (AccentSwatchRow)picker.FindName("PresetRow")!;

        Assert.Equal(1 + ThemeCatalog.AccentOptions.Count, row.VisibleSwatchesForTests.Count);
        foreach (var swatch in row.VisibleSwatchesForTests)
            Assert.InRange(swatch.TranslatePoint(new Point(swatch.ActualWidth, 0), picker).X, 0, 430);
    });

    [Fact]
    public void A_choice_row_is_one_tab_stop_and_its_arrows_wrap_past_what_cannot_be_chosen() => StaTestThread.Invoke(() =>
    {
        var choices = new[] { "Default", "Standard", "Focused", "Hidden" }
            .Select(text => new RadioButton { Content = text, Style = Shared<Style>("SegmentButton") }).ToList();
        choices[3].Visibility = Visibility.Collapsed;
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        choices.ForEach(c => panel.Children.Add(c));
        var row = new Border { Style = Shared<Style>("SegmentGroup"), Child = panel };
        Realize(row, "sharp-dark");
        Assert.True(ChoiceRow.GetIsActive(row));

        row.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));   // a window does this
        Assert.Equal([true, false, false, false], choices.Select(c => c.IsTabStop));

        choices[1].IsChecked = true;
        Assert.Equal([false, true, false, false], choices.Select(c => c.IsTabStop));

        Assert.Same(choices[2], ChoiceRow.Next(row, choices[1], 1));
        Assert.Same(choices[0], ChoiceRow.Next(row, choices[2], 1));
        Assert.Same(choices[2], ChoiceRow.Next(row, choices[0], -1));
        choices[2].IsEnabled = false;
        Assert.Same(choices[1], ChoiceRow.Next(row, choices[0], -1));
        Assert.Null(ChoiceRow.Next(row, null, 1));

        // The stop never rests on a button that cannot take focus: Tab would skip the whole row.
        choices[1].IsEnabled = false;
        Assert.Equal([true, false, false, false], choices.Select(c => c.IsTabStop));
        choices[1].IsEnabled = true;
        Assert.Equal([false, true, false, false], choices.Select(c => c.IsTabStop));
    });

    private static RadioButton Marked(AccentSwatchRow row) =>
        Assert.Single(row.VisibleSwatchesForTests, s => s.IsChecked == true);

    /// <summary>Turns on a state WPF only sets from real input, so its template triggers run.</summary>
    private static void Force(UIElement element, Type owner, string keyField) =>
        element.SetValue((DependencyPropertyKey)owner
            .GetField(keyField, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .GetValue(null)!, true);

    private static T Shared<T>(string key) => (T)Application.Current.FindResource(key);

    /// <summary>Lays the control out under one theme without touching the shared app resources.</summary>
    private static void Realize(FrameworkElement element, string themeId, double height = 60)
    {
        var host = new Border { Child = element };
        ThemeResourceApplier.Apply(host.Resources, new ThemeSettings { ThemeId = themeId });
        host.Measure(new Size(480, height));
        host.Arrange(new Rect(0, 0, 480, height));
        host.UpdateLayout();
    }

    private static Color ColorOf(Brush? brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
