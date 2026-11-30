using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;

namespace PiPlay.Tests;

/// <summary>
/// Spec section 20 on the real windows: every icon-only control has an accessible name, and a control
/// that shows no label of its own explains itself in a tooltip. Checked over each window's whole tree,
/// so a control is covered the moment it is added, with no list to keep in step.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ControlAccessibilityTests : IDisposable
{
    // Segoe Fluent / MDL2 glyphs live in the Unicode Private Use Area (0xE000 and up).
    private const int PuaStart = 0xE000;

    [Theory]
    [InlineData("source")]
    [InlineData("popout")]
    [InlineData("settings")]
    public void Every_icon_only_control_has_an_accessible_name(string window) => StaTestThread.Invoke(() =>
    {
        var w = NewWindow(window);
        try
        {
            var checkedCount = 0;
            foreach (var control in Descendants(w).OfType<ButtonBase>())
            {
                if (ShowsTextLabel(control.Content)) continue;
                checkedCount++;
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)),
                    $"{window} {Name(control)} shows only an icon and must have an accessible name.");
            }

            // Menu items open from a button, so they are reached by keyboard alone.
            foreach (var item in Descendants(w).OfType<MenuItem>())
            {
                if (ShowsTextLabel(item.Header)) continue;
                checkedCount++;
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(item)),
                    $"{window} menu item {Name(item)} shows only an icon and must have an accessible name.");
            }

            Assert.True(checkedCount > 0, $"{window} is expected to have icon-only controls.");

            // A field that holds an address or a profile name would read its value as its name.
            foreach (var field in Descendants(w).Where(e => e is TextBox or ComboBox))
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(field)),
                    $"{window} {Name(field)} holds a value and must have an accessible name.");
        }
        finally
        {
            w.Close();
        }
    });

    [Theory]
    [InlineData("source")]
    [InlineData("popout")]
    public void Every_icon_only_button_explains_itself_in_a_tooltip(string window) => StaTestThread.Invoke(() =>
    {
        var w = NewWindow(window);
        try
        {
            var checkedCount = 0;
            foreach (var control in Descendants(w).OfType<ButtonBase>())
            {
                if (ShowsTextLabel(control.Content)) continue;
                checkedCount++;
                Assert.False(string.IsNullOrWhiteSpace(TooltipText(control)),
                    $"{window} {Name(control)} shows only an icon and must have a ToolTip.");
            }

            Assert.True(checkedCount > 0, $"{window} is expected to have icon-only controls.");
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Every_settings_control_has_an_accessible_name_and_a_tooltip() => StaTestThread.Invoke(() =>
    {
        var w = NewWindow("settings");
        try
        {
            var checkedCount = 0;
            // Tabs, chips, sliders, the color picker and the icon buttons alike: a chip that only
            // says "Round" does not tell a screen reader what it rounds.
            foreach (var control in Descendants(w).Where(e => e is ButtonBase or Slider or AccentColorPicker))
            {
                checkedCount++;
                // A labeled button reads its label as its name and needs nothing more; a chip such
                // as "Round", a slider or a tab has to say what it changes.
                if (control is ButtonBase button && ShowsTextLabel(button.Content) && button is not ToggleButton)
                    continue;
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)),
                    $"Settings {Name(control)} must have an accessible name.");
                Assert.False(string.IsNullOrWhiteSpace(TooltipText(control)),
                    $"Settings {Name(control)} must have a ToolTip.");
            }

            Assert.True(checkedCount > 0, "Settings is expected to have controls.");
        }
        finally
        {
            w.Close();
        }
    });

    private static Window NewWindow(string window) => window switch
    {
        "source" => new MainWindow(new AppSettings()),
        "popout" => new PlayerWindow(
            environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540),
        "settings" => new SettingsWindow(isBrowserReady: true),
        _ => throw new ArgumentOutOfRangeException(nameof(window), window, null),
    };

    /// <summary>A string label, or an element with text in it. A glyph is not a label.</summary>
    private static bool ShowsTextLabel(object? label)
    {
        if (label is string text) return text.Length > 0 && text[0] < PuaStart;
        return label is FrameworkElement element
            && Descendants(element).OfType<TextBlock>().Any(t => !string.IsNullOrWhiteSpace(t.Text));
    }

    private static string? TooltipText(DependencyObject control) => control.GetValue(FrameworkElement.ToolTipProperty) switch
    {
        null => null,
        string text => text,
        var other => other.ToString(),
    };

    private static string Name(DependencyObject element) =>
        element.GetValue(FrameworkElement.NameProperty) as string is { Length: > 0 } name
            ? $"'{name}'"
            : $"({element.GetType().Name})";

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { w.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
