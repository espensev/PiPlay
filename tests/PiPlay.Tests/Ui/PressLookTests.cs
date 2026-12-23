using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>Every control answers a press the same way, by mouse and by keyboard, and stays readable.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class PressLookTests : IDisposable
{
    private static readonly string[] Themes = ["sharp-dark", "minimal", "soft-glass"];

    // Where each clickable style lives: the shared styles, or the resources of the window that has it.
    private static readonly (string Style, Func<FrameworkElement> Home)[] Styles =
    [
        .. new[] { "DarkButton", "AccentButton", "DangerButton", "IconButton", "AccentIconButton", "CloseIconButton",
            "PinToggle", "DarkCheckBox", "DisclosureButton", "SegmentButton", "SwitchToggle" }
            .Select(key => (key, (Func<FrameworkElement>)(() => new Border()))),
        .. new[] { "SettingsTab", "PictureCard", "QuietButton" }
            .Select(key => (key, (Func<FrameworkElement>)(() => new SettingsWindow(isBrowserReady: true)))),
        .. new[] { "LineIconButton", "ProfilesButtonStyle" }
            .Select(key => (key, (Func<FrameworkElement>)(() => new MainWindow(new AppSettings())))),
        .. new[] { "StripButton", "StripCloseButton", "StripToggle", "StripFadeToggle" }
            .Select(key => (key, (Func<FrameworkElement>)(() => new PlayerWindow(null!, "about:blank", false, null, 960, 540)))),
        ("SwatchButton", () => new AccentSwatchRow()),
        ("RowEditButton", () => new ProfilePanel()),
    ];

    internal static IEnumerable<string> Names => Styles.Select(s => s.Style);
    public static TheoryData<string> StyleNames => [.. Names];

    internal static Style Find(string style) => (Style)Styles.Single(s => s.Style == style).Home().FindResource(style);

    internal sealed class Stage : IDisposable
    {
        /// <param name="live">In a window with the keyboard, for keys that come from Windows.</param>
        public Stage(string style, string theme = "sharp-dark", bool isChecked = false, bool live = false)
        {
            ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings { ThemeId = theme });
            var found = Find(style);
            Button = (ButtonBase)Activator.CreateInstance(found.TargetType!)!;
            Button.Style = found;
            Button.Content = style.StartsWith("Strip") ? AppIcons.Star : "Save";
            if (Button is ToggleButton toggle) toggle.IsChecked = isChecked;
            Row.Children.Add(Button);
            Row.Children.Add(Next);
            if (live) Window = LiveWindow.Show(new Window { Content = Row });
            Source = live ? (HwndSource)PresentationSource.FromVisual(Row)! : UiInput.Hidden(Row);
            Button.Dispatcher.Invoke(static () => { }, DispatcherPriority.Loaded);   // the binding to IsPressed
        }

        public Window? Window { get; }
        public StackPanel Row { get; } = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        public ButtonBase Button { get; }
        public Button Next { get; } = new() { Content = "Next" };
        public HwndSource Source { get; }

        /// <summary>How big the drawn part is, against its size at rest.</summary>
        public double Scale => UiInput.Descendants<FrameworkElement>(Button)
            .Select(e => e.RenderTransform).OfType<ScaleTransform>().Select(t => t.ScaleX).Append(1.0).Min();

        public void Force(string key, bool on = true) => Force(Button, key, on);

        public static void Force(UIElement element, string key, bool on)
        {
            var owner = key.StartsWith("IsPressed") ? typeof(ButtonBase) : key.StartsWith("IsDragging") ? typeof(Thumb) : typeof(UIElement);
            element.SetValue((DependencyPropertyKey)owner.GetField(key, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!, on);
        }

        public void Dispose()
        {
            if (Window is not null) Window.Close();
            else Source.Dispose();
        }
    }

    [Theory]
    [MemberData(nameof(StyleNames))]
    public void A_press_makes_the_control_smaller_and_hover_and_focus_do_not(string style) => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage(style);
        // A hidden HWND's height depends on the desktop and its DPI. Exercise
        // both an ordinary row and the stretched row from the Windows runner.
        CheckPress(stage, 96);
        CheckPress(stage, 749);
    });

    private static void CheckPress(Stage stage, int height)
    {
        stage.Row.Height = height;
        stage.Row.UpdateLayout();
        var size = stage.Button.RenderSize;
        Assert.Equal(1, stage.Scale);
        stage.Force("IsMouseOverPropertyKey");
        stage.Force("IsKeyboardFocusedPropertyKey");
        Assert.Equal(1, stage.Scale);

        stage.Force("IsPressedPropertyKey");

        var part = Assert.Single(UiInput.Descendants<FrameworkElement>(stage.Button),
            e => e.RenderTransform is ScaleTransform { ScaleX: < 1 });
        var scale = (ScaleTransform)part.RenderTransform;
        var longest = Math.Max(part.ActualWidth, part.ActualHeight);
        Assert.True(longest > 0);
        Assert.Equal(scale.ScaleX, scale.ScaleY);
        // Six DIP along the longest edge, capped at 14% on small controls.
        Assert.Equal(Math.Min(6, longest * 0.14), longest * (1 - scale.ScaleX), 6);
        if (height == 96) Assert.InRange(stage.Scale, 0.85, 0.99);
        stage.Button.UpdateLayout();
        Assert.Equal(size, stage.Button.RenderSize);             // nothing around it moves

        stage.Force("IsPressedPropertyKey", false);
        Assert.Equal(1, stage.Scale);
        stage.Force("IsKeyboardFocusedPropertyKey", false);
        stage.Force("IsMouseOverPropertyKey", false);
    }

    [Theory]
    [InlineData("DarkButton", Key.Enter)]
    [InlineData("DarkButton", Key.Space)]
    [InlineData("AccentButton", Key.Enter)]
    [InlineData("AccentButton", Key.Space)]
    [InlineData("PinToggle", Key.Enter)]
    [InlineData("PinToggle", Key.Space)]
    [InlineData("ProfilesButtonStyle", Key.Enter)]
    [InlineData("StripButton", Key.Enter)]
    [InlineData("SwitchToggle", Key.Enter)]
    [InlineData("SwitchToggle", Key.Space)]
    [InlineData("SegmentButton", Key.Space)]
    [InlineData("DarkCheckBox", Key.Space)]
    public void Space_and_Enter_show_the_press_until_the_key_is_let_go(string style, Key key) => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage(style, live: true);
        var clicks = 0;
        stage.Button.Click += (_, _) => clicks++;
        Assert.True(stage.Button.Focus());

        for (var press = 1; press <= 2; press++)
        {
            LiveWindow.Down(key);
            Assert.True(stage.Scale < 1);

            LiveWindow.Up(key);
            Assert.Equal(1, stage.Scale);
            Assert.Equal(press, clicks);
        }
    });

    /// <summary>
    /// WPF takes a button that Space pressed out of IsPressed only when it loses the mouse. When that
    /// happened before the key came up, the button stayed pressed, and small, for good.
    /// </summary>
    [Theory]
    [InlineData("DarkButton")]
    [InlineData("PinToggle")]
    public void A_press_ends_with_the_key_also_when_something_else_took_the_mouse(string style) => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage(style, live: true);
        var clicks = 0;
        stage.Button.Click += (_, _) => clicks++;
        Assert.True(stage.Button.Focus());

        LiveWindow.Down(Key.Space);
        Assert.True(stage.Button.IsPressed);
        LiveWindow.TakeTheMouse();
        LiveWindow.Up(Key.Space);
        Assert.Equal(1, stage.Scale);
        Assert.Equal(1, clicks);

        // A mouse press that began elsewhere ends over the button.
        UiInput.Release(stage.Button);
        Assert.Equal(1, clicks);
        Assert.False(stage.Button.IsPressed);

        LiveWindow.Press(Key.Space);
        Assert.Equal(2, clicks);
        Assert.False(stage.Button.IsPressed);
    });

    public static TheoryData<string, Key> WaysToLeave()
    {
        var data = new TheoryData<string, Key>();
        foreach (var way in new[] { "the focus moves on", "the window loses the keyboard", "the control is switched off",
            "the control is taken out", "the control is hidden", "the window closes" })
            foreach (var key in new[] { Key.Space, Key.Enter })
                data.Add(way, key);
        return data;
    }

    /// <summary>The key comes up somewhere else then, or nowhere.</summary>
    [Theory]
    [MemberData(nameof(WaysToLeave))]
    public void A_held_control_that_loses_the_keyboard_is_let_go(string way, Key key) => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage("DarkButton", live: true);
        stage.Button.Focus();
        LiveWindow.Down(key);
        Assert.True(stage.Scale < 1);

        switch (way)
        {
            case "the focus moves on": stage.Next.Focus(); break;
            case "the window loses the keyboard": LiveWindow.Show(new Window()); break;
            case "the control is switched off": stage.Button.IsEnabled = false; break;
            case "the control is taken out": stage.Row.Children.Remove(stage.Button); break;
            case "the control is hidden": stage.Button.Visibility = Visibility.Collapsed; break;
            case "the window closes": stage.Window!.Close(); break;
        }
        LiveWindow.Settle();
        Assert.Equal(1, stage.Scale);

        LiveWindow.Up(key);
        Assert.Equal(1, stage.Scale);
    });

    /// <summary>Another key takes Space back: the button does nothing when Space comes up.</summary>
    [Fact]
    public void Another_key_ends_the_press_of_Space() => StaTestThread.Invoke(() =>
    {
        using var stage = new Stage("DarkButton", live: true);
        var clicks = 0;
        stage.Button.Click += (_, _) => clicks++;
        stage.Button.Focus();

        LiveWindow.Down(Key.Space);
        LiveWindow.Press(Key.A);
        Assert.Equal(1, stage.Scale);

        LiveWindow.Up(Key.Space);
        Assert.Equal((1.0, 0), (stage.Scale, clicks));
    });

    [Fact]
    public void Enter_that_belongs_to_the_dialog_presses_nothing_here() => StaTestThread.Invoke(() =>
    {
        foreach (var style in new[] { "SegmentButton", "DarkCheckBox" })
        {
            using var stage = new Stage(style);
            stage.Button.Focus();
            Assert.False(UiInput.Press(stage.Button, Key.Enter, stage.Source));
            Assert.Equal(1, stage.Scale);
        }
    });

    [Theory]
    [MemberData(nameof(StyleNames))]
    public void A_pressed_control_stays_readable_with_any_accent(string style) => StaTestThread.Invoke(() =>
    {
        foreach (var theme in Themes)
            foreach (var isChecked in new[] { false, true })
            {
                using var stage = new Stage(style, theme, isChecked);
                // The swatches paint their own color, which is their content.
                if (style is "SwatchButton") continue;
                foreach (var accent in new[] { "#2BAED0", "#000000", "#0000FF", "#8B0000", "#FFFF00", "#FFFFFF" })
                {
                    ThemeColorsInto(stage.Button, theme, accent);
                    var text = style is "PinToggle" or "IconButton" or "AccentIconButton" or "CloseIconButton"
                        or "LineIconButton" || style.StartsWith("Strip") ? 3.0 : 4.5;
                    foreach (var hover in new[] { false, true })
                    {
                        stage.Force("IsMouseOverPropertyKey", hover);
                        var before = Worst(stage.Button, theme);
                        stage.Force("IsPressedPropertyKey");
                        var ratio = Worst(stage.Button, theme);
                        stage.Force("IsPressedPropertyKey", false);
                        Assert.True(ratio >= text, $"{theme} {accent} checked={isChecked} hover={hover}: {ratio:0.00}:1, before the press {before:0.00}:1");
                    }
                }
            }
    });

    [Fact]
    public void The_slider_and_scroll_bar_thumbs_answer_too() => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings());
        var panel = new StackPanel();
        var slider = new Slider { Style = (Style)Application.Current.FindResource("DarkSlider"), Width = 200, Maximum = 10, Value = 5 };
        var bars = new[] { Orientation.Vertical, Orientation.Horizontal }.Select(way => new ScrollBar
        {
            Style = (Style)Application.Current.FindResource(typeof(ScrollBar)), Orientation = way,
            Width = way == Orientation.Vertical ? 8 : 200, Height = way == Orientation.Vertical ? 200 : 8,
            Maximum = 10, ViewportSize = 5,
        }).ToList();
        panel.Children.Add(slider);
        bars.ForEach(b => panel.Children.Add(b));
        using var source = UiInput.Hidden(panel);
        slider.Dispatcher.Invoke(static () => { }, DispatcherPriority.Loaded);

        var thumb = UiInput.Descendants<Thumb>(slider).Single();
        Stage.Force(thumb, "IsDraggingPropertyKey", true);
        var knob = (FrameworkElement)VisualTreeHelper.GetChild(thumb, 0);
        Assert.IsType<ScaleTransform>(knob.RenderTransform);
        Assert.Equal(Paint("AccentPressed"), ((SolidColorBrush)((System.Windows.Shapes.Shape)knob).Fill).Color);

        foreach (var bar in bars)
        {
            thumb = UiInput.Descendants<Thumb>(bar).Single();
            var line = (Border)VisualTreeHelper.GetChild(thumb, 0);
            Assert.Equal(Paint("SurfaceHover"), ((SolidColorBrush)line.Background).Color);
            Stage.Force(thumb, "IsDraggingPropertyKey", true);
            Assert.Equal(Paint("TextSecondary"), ((SolidColorBrush)line.Background).Color);
        }
    });

    /// <summary>A row opens on release, so the one that would open is the one that looks pressed.</summary>
    [Fact]
    public void The_profile_row_under_the_held_button_looks_pressed() => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings());
        var panel = new ProfilePanel();
        panel.Load([new Profile { Name = "A", Url = "https://www.youtube.com/watch?v=trackAAAA01" },
            new Profile { Name = "B", Url = "https://www.youtube.com/watch?v=trackBBBB02" }], null, null);
        using var source = UiInput.Hidden(panel);
        var rows = UiInput.Descendants<ListBoxItem>(panel).ToList();
        bool[] Pressed() => [.. rows.Select(r => PressLook.GetIsDown(r))];
        void Mouse(UIElement at, RoutedEvent what) => at.RaiseEvent(
            new MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = what });
        UIElement Name(int row) => UiInput.Descendants<TextBlock>(rows[row]).First(t => t.Name == "RowName");

        Mouse(Name(0), System.Windows.Input.Mouse.PreviewMouseDownEvent);
        Assert.Equal([true, false, false], Pressed());
        var row = rows[0];
        Assert.Contains(UiInput.Descendants<FrameworkElement>(row), part => part.RenderTransform is ScaleTransform);
        // Shrinking the hit area itself would repeatedly let go and press again under a still pointer.
        LiveWindow.Settle();
        var list = (ListBox)panel.FindName("List");
        foreach (var x in new[] { 1, row.ActualWidth - 1 })
        {
            var hit = list.InputHitTest(row.TranslatePoint(new Point(x, row.ActualHeight / 2), list));
            Assert.Same(row, ItemsControl.ContainerFromElement(list, (DependencyObject)hit));
        }

        Name(1).RaiseEvent(new MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.PreviewMouseMoveEvent });
        Assert.Equal([false, true, false], Pressed());

        Mouse(Name(1), System.Windows.Input.Mouse.PreviewMouseUpEvent);
        Assert.Equal([false, false, false], Pressed());

        // The pencil is pressed instead of its row.
        var pencil = UiInput.Descendants<Button>(rows[0]).Single();
        Mouse(pencil, System.Windows.Input.Mouse.PreviewMouseDownEvent);
        Assert.Equal([false, false, false], Pressed());
    });

    // An accent change only reaches a window. Here the control's own resources stand in for the app's.
    internal static void ThemeColorsInto(FrameworkElement control, string theme, string accent) =>
        ThemeResourceApplier.ApplyAccentOnly(control.Resources, accent, ThemeCatalog.PresetFor(theme));

    /// <summary>The weakest contrast between what is written on the control and what it is written on.</summary>
    private static double Worst(ButtonBase control, string theme)
    {
        var ground = ThemeColors.ParseColor(ThemeCatalog.PresetFor(theme).Palette.SurfaceBase);
        var worst = double.MaxValue;
        void Walk(DependencyObject at, Color behind)
        {
            if (at is Border { Background: SolidColorBrush fill }) behind = ThemeColors.CompositeOver(fill.Color, behind);
            var ink = at switch
            {
                TextBlock { Text.Length: > 0 } text => text.Foreground,
                LineIcon icon => icon.Foreground,
                System.Windows.Shapes.Path { IsVisible: true } path => path.Stroke,
                _ => null,
            };
            if (ink is SolidColorBrush brush) worst = Math.Min(worst, ThemeColors.ContrastRatio(brush.Color, behind));
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i), behind);
        }
        Walk(control, ground);
        Assert.NotEqual(double.MaxValue, worst);
        return worst;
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
