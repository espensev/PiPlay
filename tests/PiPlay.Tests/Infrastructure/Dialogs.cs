using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PiPlay.Models;

namespace PiPlay.Tests;

/// <summary>The profile dialogs, built but never shown, and the controls in them.</summary>
internal static class Dialogs
{
    public static SaveProfileRequest SaveRequest(string url, PopoutSnapshot? popout = null, string? updatable = null,
        Func<Window, string, bool>? mayUseName = null) => new(
        url, "Slowdown 24/7 \u2014 lo-fi beats", "Slowdown 24/7", "#2CAECF", "#3F84C0", popout, updatable,
        mayUseName ?? ((_, _) => true));

    public static EditProfileRequest EditRequest(Profile profile, PlacementData? openPopout = null,
        PlacementData? defaultPlace = null, Action<string>? preview = null, Func<Window, bool>? confirmDelete = null,
        bool defaultFocused = false, bool defaultTopmost = false) => new(
        profile, "#3F84C0", defaultFocused, defaultTopmost, openPopout, defaultPlace, preview,
        confirmDelete ?? (_ => true));

    public static IEnumerable<T> All<T>(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    public static TextBox Box(Window dialog, string name) =>
        All<TextBox>(dialog).Single(b => AutomationProperties.GetName(b) == name);

    /// <summary>A button by its UI Automation name, else by its label.</summary>
    public static T Control<T>(Window dialog, string name) where T : ContentControl =>
        All<T>(dialog).Single(b =>
            AutomationProperties.GetName(b) is { Length: > 0 } said ? said == name : b.Content as string == name);

    public static Button Button(Window dialog, string name) => Control<Button>(dialog, name);

    public static void Pick(ToggleButton choice) => choice.IsChecked = true;

    public static IEnumerable<string> Texts(Window dialog) =>
        All<TextBlock>(dialog).Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text);
}
