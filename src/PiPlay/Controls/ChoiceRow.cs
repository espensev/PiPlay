using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PiPlay.Controls;

/// <summary>
/// Makes a row of RadioButtons behave like a Windows radio group: Tab lands once, on the current
/// choice, and the arrow keys change it. WPF alone stops at every button and only moves focus.
/// </summary>
public static class ChoiceRow
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
        "IsActive", typeof(bool), typeof(ChoiceRow), new PropertyMetadata(false, OnIsActiveChanged));

    public static bool GetIsActive(DependencyObject element) => (bool)element.GetValue(IsActiveProperty);

    public static void SetIsActive(DependencyObject element, bool value) => element.SetValue(IsActiveProperty, value);

    private static void OnIsActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement row || !(bool)e.NewValue) return;
        row.Loaded += (_, _) =>
        {
            foreach (var choice in Choices(row))
            {
                choice.IsEnabledChanged -= Choice_IsEnabledChanged;   // Loaded can come more than once
                choice.IsEnabledChanged += Choice_IsEnabledChanged;
            }
            PlaceTabStop(row);
        };
        row.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => PlaceTabStop(row)));
        row.PreviewKeyDown += Row_PreviewKeyDown;
    }

    private static void Choice_IsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var parent = VisualTreeHelper.GetParent((DependencyObject)sender);
        while (parent is not null && !GetIsActive(parent)) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not null) PlaceTabStop(parent);
    }

    private static void Row_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var step = e.Key switch
        {
            Key.Left or Key.Up => -1,
            Key.Right or Key.Down => 1,
            _ => 0,
        };
        if (step == 0 || Keyboard.Modifiers != ModifierKeys.None) return;
        if (Next((DependencyObject)sender, e.OriginalSource as RadioButton, step) is not { } next) return;
        next.Focus();
        next.IsChecked = true;
        e.Handled = true;
    }

    /// <summary>The choice <paramref name="step"/> places along, wrapping at both ends.</summary>
    internal static RadioButton? Next(DependencyObject row, RadioButton? from, int step)
    {
        var choices = Choices(row).Where(CanBeChosen).ToList();
        var index = from is null ? -1 : choices.IndexOf(from);
        return index < 0 ? null : choices[(index + step + choices.Count) % choices.Count];
    }

    /// <summary>One stop: the checked choice, or the first one when the checked one cannot take focus.</summary>
    internal static void PlaceTabStop(DependencyObject row)
    {
        var choices = Choices(row).ToList();
        var stop = choices.Find(c => c.IsChecked == true && CanBeChosen(c)) ?? choices.Find(CanBeChosen);
        foreach (var choice in choices) choice.IsTabStop = choice == stop;
    }

    private static bool CanBeChosen(RadioButton choice) =>
        choice.IsEnabled && choice.Visibility == Visibility.Visible;

    private static IEnumerable<RadioButton> Choices(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is RadioButton choice) yield return choice;
            else
                foreach (var nested in Choices(child)) yield return nested;
        }
    }
}
