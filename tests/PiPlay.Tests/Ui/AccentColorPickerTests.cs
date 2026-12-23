using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PiPlay;
using PiPlay.Controls;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Wpf)]
public class AccentColorPickerTests
{
    [Fact]
    public void AccentColorPicker_holds_a_color_whatever_it_is_given() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker { SelectedColor = "#38D996" };
        Assert.Equal("#38D996", picker.SelectedColor);

        picker.SelectedColor = "787878";
        Assert.Equal("#787878", picker.SelectedColor);

        picker.SelectedColor = "not-a-color";
        Assert.Equal("#787878", picker.SelectedColor);
        picker.SelectedColor = "#38D996";
        Assert.Equal("#38D996", picker.SelectedColor);
    });

    [Fact]
    public void AccentColorPicker_raises_preview_for_valid_values_only() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker { SelectedColor = "#00D4FF" };
        string? last = null;
        picker.PreviewColorChanged += hex => last = hex;

        picker.SelectedColor = "#A78BFA";
        Assert.Equal("#A78BFA", last);

        picker.SelectedColor = "#787878";
        Assert.Equal("#787878", last);

        picker.SelectedColor = "not-a-color";
        Assert.Equal("#787878", last);
    });

    [Fact]
    public void AccentColorPicker_preserves_hue_and_saturation_through_a_brightness_round_trip() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker { SelectedColor = "#A78BFA" };
        var slider = (Slider)picker.FindName("ValueSlider")!;
        var (h0, _, _) = ColorMath.RgbToHsv(ThemeColors.ParseColor(picker.SelectedColor));

        slider.Value = 0.0;
        slider.Value = 1.0;

        var (h1, s1, _) = ColorMath.RgbToHsv(ThemeColors.ParseColor(picker.SelectedColor));
        Assert.True(s1 > 0.3, $"saturation collapsed to {s1:F2} after a brightness round trip");
        Assert.Equal(h0, h1, 0);
    });

    [Fact]
    public void AccentColorPicker_does_not_rewrite_the_channel_box_being_edited() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker { SelectedColor = "#00D4FF" };
        var r = (TextBox)picker.FindName("RInput")!;
        r.Text = "05";
        Assert.Equal("05", r.Text);
        Assert.Equal("#05D4FF", picker.SelectedColor);
    });

    [Fact]
    public void AccentColorPicker_presets_match_the_catalog() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker();
        var row = (AccentSwatchRow)picker.FindName("PresetRow")!;
        Assert.Equal(ThemeCatalog.AccentOptions.Select(o => o.HexColor), row.VisibleSwatchesForTests.Select(s => s.Tag));

        // The row marks the current color, whichever control it came from, and picking one changes it.
        picker.SelectedColor = ThemeCatalog.AccentOptions[3].HexColor;
        Assert.True(row.VisibleSwatchesForTests[3].IsChecked);
        row.VisibleSwatchesForTests[5].IsChecked = true;
        Assert.Equal(ThemeCatalog.AccentOptions[5].HexColor, picker.SelectedColor);

        picker.SelectedColor = "#123456";
        Assert.Equal("#123456", Assert.Single(row.VisibleSwatchesForTests, s => s.IsChecked == true).Tag);
        ((TextBox)picker.FindName("HexInput")!).Text = "#12";   // not finished: the color is still the last one
        Assert.Equal("#123456", Assert.Single(row.VisibleSwatchesForTests, s => s.IsChecked == true).Tag);

        picker.ShowsSwatches = false;
        Assert.Equal(Visibility.Collapsed, row.Visibility);
    });

    [Fact]
    public void AccentColorPicker_reuses_a_frozen_disc_for_the_same_pixel_size_and_dpi() => StaTestThread.Invoke(() =>
    {
        var first = AccentColorPicker.GetCachedDiscForTests(185, 185, 120.0, 120.0);
        var repeated = AccentColorPicker.GetCachedDiscForTests(185, 185, 120.0, 120.0);
        var differentDpi = AccentColorPicker.GetCachedDiscForTests(185, 185, 144.0, 144.0);

        Assert.Same(first, repeated);
        Assert.True(first.IsFrozen);
        Assert.Equal(185, first.PixelWidth);
        Assert.Equal(185, first.PixelHeight);
        Assert.NotSame(first, differentDpi);
        Assert.True(differentDpi.IsFrozen);
    });

    [Fact]
    public void A_drag_that_does_not_belong_to_the_disc_leaves_the_color_alone() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker { SelectedColor = "#38D996" };
        using var source = UiInput.Hidden(picker);
        var disc = (HueDisc)picker.FindName("HueSatDisc");
        Assert.True(disc.ActualWidth > 0);
        picker.MoveOnDisc(MouseButtonState.Pressed, new Point(0, 0));
        Assert.Equal("#38D996", picker.SelectedColor);
    });

    [Fact]
    public void AccentColorPicker_hue_wheel_releases_mouse_capture_on_mouse_up_and_unloaded() =>
        StaTestThread.Invoke(() =>
        {
            var picker = new AccentColorPicker();
            var disc = (HueDisc)picker.FindName("HueSatDisc")!;

            disc.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent,
            });
            disc.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            });
            Assert.False(disc.IsMouseCaptured);

            disc.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent,
            });
            picker.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent, picker));
            Assert.False(disc.IsMouseCaptured);
        });
}
