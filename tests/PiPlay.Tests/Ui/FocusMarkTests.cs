using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>Whoever uses the keyboard sees where it is, on every control, in every theme and with any accent.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class FocusMarkTests : IDisposable
{
    /// <summary>Every style that takes the keyboard. The pencil on a profile row does not: F2 is its key.</summary>
    public static TheoryData<string> StyleNames =>
        [.. PressLookTests.Names.Where(s => s != "RowEditButton"), "DarkTextBox", "DarkSlider"];

    private static Color[] Render(FrameworkElement root)
    {
        root.UpdateLayout();
        var (width, height) = ((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var bytes = new byte[width * height * 4];
        bitmap.CopyPixels(bytes, width * 4, 0);
        return [.. Enumerable.Range(0, width * height).Select(i => Color.FromRgb(bytes[i * 4 + 2], bytes[i * 4 + 1], bytes[i * 4]))];
    }

    /// <summary>
    /// The mark is a line around the control, or around the part that shows its state, and each point of it
    /// changes by 3:1 or more when the keyboard arrives. That is also so when the control is on: in a row of
    /// choices the keyboard is always on the chosen one.
    /// </summary>
    [Theory]
    [MemberData(nameof(StyleNames))]
    public void The_control_with_the_keyboard_has_a_frame_that_stands_out(string style) => StaTestThread.Invoke(() =>
    {
        foreach (var theme in new[] { "sharp-dark", "minimal", "soft-glass" })
        {
            ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings { ThemeId = theme });
            var found = Application.Current.TryFindResource(style) as Style ?? PressLookTests.Find(style);
            var control = (Control)Activator.CreateInstance(found.TargetType!)!;
            control.Style = found;
            if (control is ContentControl labelled) labelled.Content = style.StartsWith("Strip") ? AppIcons.Star : "Save";
            var ground = new Border
            {
                Padding = new Thickness(8), Child = control, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };
            ground.SetResourceReference(Border.BackgroundProperty, "SurfaceBase");
            using var source = UiInput.Hidden(ground);
            control.Dispatcher.Invoke(static () => { }, DispatcherPriority.Loaded);
            var part = (PressLook.GetPart(control) ?? (control is Slider ? "Thumb" : null)) is { } name
                ? (FrameworkElement)control.Template.FindName(name, control) : control;
            var outline = 2 * (part.ActualWidth + part.ActualHeight);

            foreach (var isOn in control is ToggleButton ? new[] { false, true } : [false])
                foreach (var accent in new[] { "#2BAED0", "#000000", "#8B0000", "#FFFF00", "#FFFFFF" })
                {
                    if (control is ToggleButton toggle) toggle.IsChecked = isOn;
                    PressLookTests.ThemeColorsInto(control, theme, accent);
                    var key = control is TextBox ? "IsKeyboardFocusWithinPropertyKey" : "IsKeyboardFocusedPropertyKey";
                    var without = Render(ground);
                    PressLookTests.Stage.Force(control, key, true);
                    var with = Render(ground);
                    PressLookTests.Stage.Force(control, key, false);

                    var marked = with.Zip(without).Count(p => ThemeColors.ContrastRatio(p.First, p.Second) >= 3);
                    // Not the whole outline: round corners are shorter, and their edges are blended.
                    Assert.True(marked >= outline * 2 / 3,
                        $"{theme} {accent} on={isOn}: {marked} px of an outline of {outline:0} px stand out");
                }
        }
    });

    private static readonly Profile[] Two =
    [
        new() { Name = "A", Url = "https://www.youtube.com/watch?v=trackAAAA01" },
        new() { Name = "B", Url = "https://www.youtube.com/watch?v=trackBBBB02" },
    ];

    private static bool HasFrame(ListBoxItem row) => AdornerLayer.GetAdornerLayer(row)?.GetAdorners(row) is { Length: > 0 };

    /// <summary>The pointer takes the keyboard along from row to row, and there the highlight is enough.</summary>
    [Fact]
    public void A_profile_row_has_the_frame_after_a_key_and_not_after_the_mouse() => StaTestThread.Invoke(() =>
    {
        var panel = new ProfilePanel();
        panel.Load(Two, Two[0], null);
        LiveWindow.Show(new Window { Content = panel });
        var device = typeof(InputManager).GetProperty("MostRecentInputDevice")!;
        ListBoxItem Row() => Assert.IsType<ListBoxItem>(Keyboard.FocusedElement);

        device.SetValue(InputManager.Current, Mouse.PrimaryDevice);
        panel.FocusHighlight();
        LiveWindow.Settle();
        Assert.False(HasFrame(Row()));

        LiveWindow.Press(Key.Down);
        Assert.Equal("B, Video", ((ProfilePanel.Row)Row().Content).AutomationName);
        Assert.True(HasFrame(Row()));
    });

    [Fact]
    public void An_empty_panel_with_nothing_to_press_says_so() => StaTestThread.Invoke(() =>
    {
        const string why = "Open a video, playlist or channel to save it";
        var panel = new ProfilePanel();
        LiveWindow.Show(new Window { Content = panel });

        panel.Load([], null, why);
        LiveWindow.Settle();
        panel.FocusHighlight();
        Assert.Same(panel, Keyboard.FocusedElement);
        var peer = UIElementAutomationPeer.CreatePeerForElement(panel);
        Assert.Equal(("No saved profiles", why), (peer.GetName(), peer.GetHelpText()));
        Assert.True(peer.HasKeyboardFocus());

        panel.Load(Two, null, why);
        Assert.Equal(("Profiles", ""), (peer.GetName(), peer.GetHelpText()));
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings());
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
    });
}
