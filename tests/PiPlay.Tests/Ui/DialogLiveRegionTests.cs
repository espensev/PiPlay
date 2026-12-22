using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PiPlay.Models;

namespace PiPlay.Tests;

/// <summary>
/// A validation line under a dialog field is announced when it appears: a screen reader user who
/// presses Save hears why nothing was saved.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class DialogLiveRegionTests
{
    private const string Video = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";

    [Theory]
    [InlineData("save", "Profile name", "", "Enter a profile name.")]
    [InlineData("edit", "Profile name", "  ", "Enter a profile name.")]
    [InlineData("edit", "Profile address", "not a url", "Enter a supported YouTube URL.")]
    [InlineData("edit", "Profile address", "https://www.youtube.com/", "Enter a supported YouTube URL.")]
    public void Validation_text_under_a_field_is_announced_when_it_appears(
        string which, string field, string typed, string reason) => StaTestThread.Invoke(() =>
    {
        var (dialog, saved) = which == "save"
            ? Save()
            : Edit();
        var box = Dialogs.Box(dialog, field);
        // The validation line lives directly under its field.
        var body = (Panel)box.Parent;
        var line = (TextBlock)body.Children[body.Children.IndexOf(box) + 1];
        box.Text = typed;
        Assert.Equal(Visibility.Collapsed, line.Visibility);

        UiInput.Click(Dialogs.Button(dialog, "Save"));

        Assert.Equal(Visibility.Visible, line.Visibility);
        Assert.Equal(reason, line.Text);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(line));
        Assert.False(saved());

        box.Text = typed + "x";
        Assert.Equal(Visibility.Collapsed, line.Visibility);
    });

    private static (Window, Func<bool>) Save()
    {
        var (window, choice) = ProfileDialogs.BuildSave(null, Dialogs.SaveRequest(Video));
        return (window, () => choice() is not null);
    }

    private static (Window, Func<bool>) Edit()
    {
        var (window, choice) = ProfileDialogs.BuildEdit(
            null, Dialogs.EditRequest(new Profile { Name = "Work Mix", Url = Video }));
        return (window, () => choice() is not null);
    }
}
