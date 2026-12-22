using System.Windows;

namespace PiPlay.Theme;

/// <summary>The words an empty <c>DarkTextBox</c> shows, saying what it takes.</summary>
public static class TextBoxHint
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(TextBoxHint), new FrameworkPropertyMetadata(null));

    public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string? value) => element.SetValue(TextProperty, value);
}
