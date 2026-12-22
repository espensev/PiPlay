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
    public void AccentColorPicker_recovery_restores_the_last_valid_color() => StaTestThread.Invoke(() =>
    {
        var picker = new AccentColorPicker { SelectedColor = "#38D996" };

        picker.SelectedColor = "not-a-color";
        Assert.False(picker.IsSelectedReadable);

        picker.UseNearestReadable();
        Assert.True(picker.IsSelectedReadable);
        Assert.Equal("#38D996", picker.SelectedColor);
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { w.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
