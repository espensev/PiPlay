using System.Windows;
using System.Windows.Controls;

namespace PiPlay.Controls;

/// <summary>
/// A border whose lines cover whole pixels at every display scale. At 150 % a line of 1 would be one and a half
/// pixels wide, the half one blurred. What stands above it has to end on a whole pixel too. Its content is not
/// rounded: that cuts off text at such scales.
/// </summary>
public sealed class SharpBorder : Border
{
    public SharpBorder() => UseLayoutRounding = true;

    protected override void OnVisualChildrenChanged(DependencyObject? added, DependencyObject? removed)
    {
        base.OnVisualChildrenChanged(added, removed);
        if (added is FrameworkElement child) child.UseLayoutRounding = false;
    }

    /// <summary>
    /// The window came to a screen with another scale. A border keeps the pens it made for the first one until its
    /// thickness changes.
    /// </summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        var lines = BorderThickness;
        SetCurrentValue(BorderThicknessProperty, default(Thickness));
        SetCurrentValue(BorderThicknessProperty, lines);
    }
}
