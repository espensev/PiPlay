using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PiPlay.Controls;

/// <summary>
/// One answer to a press, for every control: it gets a little smaller for as long as it is held, by the
/// mouse, Space or Enter. Hover only ever changes a color, so the two cannot be mistaken for each other.
/// And because no color changes, a label is as readable as before in every theme. The shared styles switch
/// it on by binding <see cref="IsHeldProperty"/>.
/// </summary>
public static class PressLook
{
    // Up to this much narrower in all, but a small icon button never below the scale after it.
    private const double Shrink = 6.0;
    private const double Smallest = 0.86;

    /// <summary>What the control calls pressed: IsPressed for a button, IsDragging for a thumb.</summary>
    public static readonly DependencyProperty IsHeldProperty = DependencyProperty.RegisterAttached(
        "IsHeld", typeof(bool), typeof(PressLook), new PropertyMetadata(false, OnHeldChanged));

    /// <summary>
    /// Space or Enter went down on the button and is not up yet. IsPressed does not tell: WPF never sets it
    /// for Enter, and after Space it resets it only when the button loses the mouse that Space took.
    /// </summary>
    private static readonly DependencyProperty IsKeyDownProperty = DependencyProperty.RegisterAttached(
        "IsKeyDown", typeof(bool), typeof(PressLook), new PropertyMetadata(false, OnHeldChanged));

    private static readonly DependencyPropertyKey IsDownPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "IsDown", typeof(bool), typeof(PressLook), new PropertyMetadata(false));

    /// <summary>Either of the two, for a template that also changes a color.</summary>
    public static readonly DependencyProperty IsDownProperty = IsDownPropertyKey.DependencyProperty;

    /// <summary>The template part that gets smaller. The whole control by default.</summary>
    public static readonly DependencyProperty PartProperty = DependencyProperty.RegisterAttached(
        "Part", typeof(string), typeof(PressLook), new PropertyMetadata(null));

    static PressLook()
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase), Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnKeyDown));
        EventManager.RegisterClassHandler(typeof(ButtonBase), Keyboard.PreviewKeyUpEvent, new KeyEventHandler(OnKeyUp));
        EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
        EventManager.RegisterClassHandler(typeof(ButtonBase), Keyboard.LostKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((sender, _) => LetGo((DependencyObject)sender)));
    }

    public static bool GetIsHeld(DependencyObject d) => (bool)d.GetValue(IsHeldProperty);
    public static void SetIsHeld(DependencyObject d, bool value) => d.SetValue(IsHeldProperty, value);
    public static bool GetIsDown(DependencyObject d) => (bool)d.GetValue(IsDownProperty);
    public static string? GetPart(DependencyObject d) => (string?)d.GetValue(PartProperty);
    public static void SetPart(DependencyObject d, string? value) => d.SetValue(PartProperty, value);

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource)) return;
        // One press is one click. WPF clicks again for as long as Enter is held.
        if (e.Key is Key.Space or Key.Enter && e.IsHeld())
        {
            e.Handled = true;
            return;
        }
        var button = (DependencyObject)sender;
        // The button's own rules: a radio button or check box leaves Enter to the dialog, and any other key
        // takes Space back.
        if (e.Key == Key.Space || e.Key == Key.Enter && KeyboardNavigation.GetAcceptsReturn(button))
            button.SetValue(IsKeyDownProperty, true);
        else LetGo(button);
    }

    private static void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter) LetGo((DependencyObject)sender);
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        // ButtonBase ignores a capture loss while Space is down. By the time it clicks, Space is up
        // and it needs that notification to clear IsPressed. Never take capture from its new owner.
        var button = (ButtonBase)sender;
        if (button == e.OriginalSource && button.ClickMode == ClickMode.Release && button.IsPressed && !button.IsMouseCaptured)
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
            {
                RoutedEvent = Mouse.LostMouseCaptureEvent,
            });
    }

    private static void LetGo(DependencyObject button)
    {
        if (!(bool)button.GetValue(IsKeyDownProperty)) return;
        button.ClearValue(IsKeyDownProperty);
    }

    private static void OnHeldChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var down = GetIsHeld(d) || (bool)d.GetValue(IsKeyDownProperty);
        if (down == GetIsDown(d) || d is not Control control) return;
        d.SetValue(IsDownPropertyKey, down);

        var part = GetPart(d) is { } name
            ? control.Template?.FindName(name, control) as FrameworkElement
            : VisualTreeHelper.GetChildrenCount(d) > 0 ? VisualTreeHelper.GetChild(d, 0) as FrameworkElement : null;
        if (part is null) return;
        var longest = Math.Max(part.ActualWidth, part.ActualHeight);
        if (!down || longest <= 0)
        {
            part.ClearValue(UIElement.RenderTransformProperty);
            part.ClearValue(UIElement.RenderTransformOriginProperty);
            return;
        }

        // The control's own bounds stay, so a press near its edge is still on it.
        var scale = Math.Max(Smallest, 1 - Shrink / longest);
        part.RenderTransformOrigin = new Point(0.5, 0.5);
        part.RenderTransform = new ScaleTransform(scale, scale);
    }
}
