using System.Windows;
using System.Windows.Controls;
using PiPlay;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Wpf)]
public class DialogsCopyTests : IDisposable
{
    [Fact]
    public void FormatBoundsSummary_shows_position_and_size() =>
        Assert.Equal(
            "Popout position and size: 1200 × 675 at 240, 120",
            Prompt.FormatBoundsSummary(new PlacementData
            {
                X = 240,
                Y = 120,
                Width = 1200,
                Height = 675,
                DpiScale = 1.0,
            }));

    [Fact]
    public void AccentColorPicker_recovery_restores_the_last_valid_color() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker { SelectedColor = "#38D996" };

        picker.SelectedColor = "not-a-color";
        Assert.False(picker.IsSelectedReadable);

        picker.UseNearestReadable();
        Assert.True(picker.IsSelectedReadable);
        Assert.Equal("#38D996", picker.SelectedColor);
    });

    [Fact]
    public void Save_profile_button_is_disabled_with_a_reason_when_no_savable_page_is_open() =>
        StaTestThread.Invoke(() =>
        {
            var w = new MainWindow();
            var star = (Button)w.FindName("SaveProfileButton")!;
            var menu = (System.Windows.Controls.MenuItem)w.FindName("SaveProfileMenuItem")!;

            w.SetLastUrlForTests("https://example.com/");
            w.UpdateSourceCommandAvailabilityForTests();
            Assert.False(star.IsEnabled, "the save-profile star must be disabled on an unsavable page");
            Assert.Equal("Open a video to save a profile", star.ToolTip);
            Assert.False(menu.IsEnabled);

            w.SetLastUrlForTests("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
            w.UpdateSourceCommandAvailabilityForTests();
            Assert.True(star.IsEnabled);
            Assert.NotEqual("Open a video to save a profile", star.ToolTip);
        });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { w.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
