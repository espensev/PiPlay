using System.Windows.Automation;
using System.Windows.Controls;

namespace PiPlay.Tests;

/// <summary>
/// Hears the live texts of a window as another program does, through Windows' own UI Automation. For a test
/// that is not on the UI thread.
/// </summary>
internal sealed class ScreenReader : IDisposable
{
    private readonly List<string> _heard = [];
    private readonly AutomationElement _window;
    private readonly int _copies;

    /// <param name="line">A live text in the window. It is announced once, to count how often that is heard:
    /// Windows can hand one announcement over more than once.</param>
    public ScreenReader(IntPtr window, TextBlock line)
    {
        _window = AutomationElement.FromHandle(window);
        Automation.AddAutomationEventHandler(AutomationElementIdentifiers.LiveRegionChangedEvent, _window,
            TreeScope.Subtree, Hear);
        StaTestThread.Invoke(() => Prompt.Announce(line));
        _copies = Listen(1, quiet: 1000).Length;         // a copy missed here would fail every later count
        Assert.NotEqual(0, _copies);
    }

    private void Hear(object sender, AutomationEventArgs e)
    {
        lock (_heard) _heard.Add(((AutomationElement)sender).Current.Name);
    }

    private string[] Listen(int atLeast, int quiet = 200)
    {
        for (var i = 0; i < 100; i++)
        {
            lock (_heard)
                if (_heard.Count >= atLeast) break;
            Thread.Sleep(20);
        }
        Thread.Sleep(quiet);                             // and nothing after it
        lock (_heard)
        {
            var said = _heard.ToArray();
            _heard.Clear();
            return said;
        }
    }

    public void HearsNothing() => Assert.Empty(Listen(0));

    /// <summary>One announcement, no more, of a text that starts like this.</summary>
    public void HearsOnce(string start)
    {
        var said = Listen(_copies);
        Assert.True(said.Length == _copies, $"{said.Length / (double)_copies} announcements: {string.Join(" | ", said)}");
        Assert.All(said, line => Assert.StartsWith(start, line));
    }

    public void Dispose() => Automation.RemoveAutomationEventHandler(
        AutomationElementIdentifiers.LiveRegionChangedEvent, _window, Hear);
}
