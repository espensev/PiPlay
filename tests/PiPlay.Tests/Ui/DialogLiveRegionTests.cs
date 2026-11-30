using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace PiPlay.Tests;

/// <summary>
/// A validation line under a dialog field is announced when it appears: a screen reader user who
/// presses Save hears why nothing was saved. The dialogs are real and modal; they are hidden through
/// an implicit style before their first frame, the way SettingsDialogTransactionTests opens Settings.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class DialogLiveRegionTests : IDisposable
{
    [Fact]
    public void Validation_text_under_a_field_is_announced_when_it_appears() => StaTestThread.Invoke(() =>
    {
        // A save that cannot succeed, and the field whose reason is shown for it.
        var cases = new (string Name, Func<object?> Show, string Field)[]
        {
            ("name prompt, empty name", () => Prompt.AskText(null!, "Save profile", "Name the profile.", requireNonEmpty: true), "Save profile"),
            ("profile editor, empty name", () => Prompt.EditProfile(null!, "", "https://www.youtube.com/watch?v=dQw4w9WgXcQ"), "Profile name"),
            ("profile editor, invalid URL", () => Prompt.EditProfile(null!, "Work Mix", "not a url"), "Profile URL"),
        };

        foreach (var (name, show, field) in cases)
        {
            TextBlock? line = null;
            DriveHiddenDialog(show, dialog =>
            {
                var box = Descendants(dialog).OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == field);
                // The validation line lives directly under its field.
                var body = (Panel)box.Parent;
                line = (TextBlock)body.Children[body.Children.IndexOf(box) + 1];
                Assert.Equal(Visibility.Collapsed, line.Visibility);

                Descendants(dialog).OfType<Button>().Single(b => b.IsDefault)
                    .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                Assert.Equal(Visibility.Visible, line.Visibility);
                Assert.False(string.IsNullOrWhiteSpace(line.Text), "the validation line must say what is wrong.");
            });

            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(line!));
        }
    });

    // The interaction for the dialog about to open. Tests reach this only inside StaTestThread.Invoke,
    // which serializes every WPF test, so one static field is enough.
    private static Action<Window>? s_interact;

    private static void DriveHiddenDialog(Func<object?> show, Action<Window> interact)
    {
        s_interact = interact;
        var resources = Application.Current.Resources;
        var previous = resources[typeof(Window)];
        resources[typeof(Window)] = new Style(typeof(Window))
        {
            Setters =
            {
                new Setter(Window.OpacityProperty, 0.0),          // nothing painted
                new Setter(Window.ShowActivatedProperty, false),  // and it takes no focus
            },
        };

        Exception? failure = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1) };
        timer.Tick += (_, _) =>
        {
            var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(d => d.IsVisible);
            if (dialog is null) return;   // not shown yet; the next tick looks again
            timer.Stop();
            try
            {
                // Hidden before it was ever shown. Fail rather than put a window on the owner's desktop.
                if (dialog.Opacity != 0)
                    throw new InvalidOperationException("The dialog became visible before it was hidden.");
                s_interact?.Invoke(dialog);
            }
            catch (Exception e)
            {
                failure = e;
            }
            finally
            {
                s_interact = null;
                if (dialog.IsVisible) dialog.Close();   // ends the modal loop
            }
        };
        timer.Start();
        try
        {
            show();
        }
        finally
        {
            timer.Stop();
            resources.Remove(typeof(Window));
            if (previous is not null) resources[typeof(Window)] = previous;
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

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
