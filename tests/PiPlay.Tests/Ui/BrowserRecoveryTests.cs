using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

namespace PiPlay.Tests;

/// <summary>
/// Review M-5 follow-up, recovery state machine: a browser-process exit invalidates the shared
/// environment, queues a rebuild of the Source browser control and closes the open Popout; a
/// render-process exit keeps the core and only re-navigates. Driven through the internal seams
/// because a real WebView2 cannot run in this lane; the owner checks live behavior separately.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class BrowserRecoveryTests : IDisposable
{
    private static PlayerWindow NewPlayer() =>
        new(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540);

    [Fact]
    public void Non_terminal_process_failures_are_logged_only() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow();
        try
        {
            window.SetBrowserReadyForTests(true);
            var panel = (UIElement)window.FindName("RuntimeErrorPanel")!;
            var invalidationsBefore = PiPlay.App.SharedWebViewEnvironment.InvalidateCountForTests;

            window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.GpuProcessExited);
            window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive);

            Assert.Equal(Visibility.Collapsed, panel.Visibility);
            Assert.False(window.BrowserRebuildPendingForTests);
            Assert.Equal(invalidationsBefore, PiPlay.App.SharedWebViewEnvironment.InvalidateCountForTests);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Browser_process_exit_invalidates_environment_queues_rebuild_and_closes_popout() =>
        StaTestThread.Invoke(() =>
        {
            var window = new MainWindow();
            var player = NewPlayer();
            var closed = false;
            player.PlayerClosed += (_, _) => closed = true;
            window.AttachPlayerForTests(player);
            try
            {
                var panel = (UIElement)window.FindName("RuntimeErrorPanel")!;
                var download = (UIElement)window.FindName("DownloadRuntimeButton")!;
                var title = (TextBlock)window.FindName("RuntimeErrorTitle")!;
                var invalidationsBefore = PiPlay.App.SharedWebViewEnvironment.InvalidateCountForTests;

                window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);

                Assert.True(closed, "An open Popout is dead after a browser-process exit and must close.");
                Assert.Equal(invalidationsBefore + 1, PiPlay.App.SharedWebViewEnvironment.InvalidateCountForTests);
                Assert.True(window.BrowserRebuildPendingForTests);
                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.Equal(Visibility.Collapsed, download.Visibility);
                Assert.Equal("The browser stopped", title.Text);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public void Render_process_exit_shows_recovery_without_queuing_a_rebuild() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow();
        try
        {
            var panel = (UIElement)window.FindName("RuntimeErrorPanel")!;
            var invalidationsBefore = PiPlay.App.SharedWebViewEnvironment.InvalidateCountForTests;

            window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.RenderProcessExited);

            Assert.Equal(Visibility.Visible, panel.Visibility);
            Assert.False(window.BrowserRebuildPendingForTests);   // the core is alive; Retry only navigates
            Assert.Equal(invalidationsBefore, PiPlay.App.SharedWebViewEnvironment.InvalidateCountForTests);
            Assert.Null(window.RetrySourceUrlForTests);            // no core here, so no page to return to
        }
        finally
        {
            window.Close();
        }
    });

    // A fresh CoreWebView2 reports "about:blank" for Source (measured on the real runtime, SDK
    // 1.0.3967.48): not null, not empty. Treated as an address it becomes a YouTube search.
    [Theory]
    [InlineData("about:blank", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("edge://crash", null)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("http://example.test/watch", "http://example.test/watch")]
    public void Retry_address_only_accepts_a_real_page(string? coreSource, string? expected)
    {
        Assert.Equal(expected, MainWindow.RetryAddress(coreSource));
    }

    // The core is dead after a browser-process exit and cannot say which page the Source was on. The
    // address box cannot either: it is empty on Home and while the Popout has the video, and it holds
    // whatever is being typed.
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", null, false)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "lofi play", false)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/@typed", false)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", null, true)]
    [InlineData("https://www.youtube.com/", null, false)]
    [InlineData("https://www.youtube.com/", "lofi play", false)]
    public void Browser_process_exit_returns_to_the_page_the_Source_was_on(string page, string? typed, bool poppedOut) =>
        StaTestThread.Invoke(() =>
        {
            var window = new MainWindow();
            try
            {
                window.SourceAddressChangedForTests(page);
                window.SetLastUrlForTests("https://www.youtube.com/@last-session");
                if (typed is not null) ((TextBox)window.FindName("UrlBox")!).Text = typed;
                if (poppedOut)
                {
                    window.AttachPlayerForTests(NewPlayer());
                    window.ShowSourcePlaceholder(true);
                }

                window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);

                Assert.Equal(page, window.RetrySourceUrlForTests);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public void Browser_process_exit_without_a_real_page_has_none_to_return_to() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow();
        try
        {
            ((TextBox)window.FindName("UrlBox")!).Text = "https://www.youtube.com/@typed";   // never opened
            window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);
            Assert.Null(window.RetrySourceUrlForTests);

            window.SourceAddressChangedForTests("about:blank");
            window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);
            Assert.Null(window.RetrySourceUrlForTests);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Retry_after_a_browser_process_exit_rebuilds_the_control() => StaTestThread.Invoke(() =>
    {
        // Live finding (SDK 1.0.3967.48): a control whose browser process died throws from its
        // CoreWebView2 getter, and refreshing command state reads that getter for the Back button.
        // So the rebuild runs before anything else in the retry. This lane has no live browser, so it
        // can prove the rebuild happens on the real Retry path, not the throwing itself; the live
        // check on a built app covers that.
        var window = new MainWindow();
        try
        {
            window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);
            var dead = (WebView2)window.FindName("Browser")!;

            window.RetryBrowserForTests();

            Assert.False(window.BrowserRebuildPendingForTests);
            Assert.NotSame(dead, window.FindName("Browser"));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Rebuild_replaces_the_browser_control_in_place_with_the_same_style() =>
        StaTestThread.Invoke(() =>
        {
            var window = new MainWindow();
            try
            {
                window.HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);
                Assert.True(window.BrowserRebuildPendingForTests);

                var dead = (WebView2)window.FindName("Browser")!;
                var parent = (Panel)dead.Parent;
                var index = parent.Children.IndexOf(dead);
                var style = dead.Style;

                window.RebuildBrowserControlForTests();

                var replacement = (WebView2)window.FindName("Browser")!;
                Assert.NotSame(dead, replacement);
                Assert.Same(style, replacement.Style);            // same margins and Maximized trigger
                Assert.Same(parent, replacement.Parent);
                Assert.Equal(index, parent.Children.IndexOf(replacement));
                Assert.False(parent.Children.Contains(dead));     // the dead control left the tree
                Assert.False(window.BrowserRebuildPendingForTests);
                Assert.Null(window.WiredSourceCoreForTests);      // the next init re-subscribes once
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public void Popout_render_process_exit_reloads_its_current_url() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        try
        {
            w.HandlePlayerProcessFailedForTests(CoreWebView2ProcessFailedKind.RenderProcessExited);

            Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", w.RenderRecoveryUrlForTests);
            Assert.False(w.IsClosedForTests);
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Popout_reloads_its_page_once_then_leaves_the_crash_to_the_user() => StaTestThread.Invoke(() =>
    {
        // A renderer that crashes again on reload must not loop crash -> reload -> crash for as long
        // as the Popout stays open. One automatic reload; after that WebView2's own crash page stays.
        var w = NewPlayer();
        try
        {
            w.HandlePlayerProcessFailedForTests(CoreWebView2ProcessFailedKind.RenderProcessExited);
            Assert.Equal(1, w.RenderRecoveryAttemptsForTests);

            w.HandlePlayerProcessFailedForTests(CoreWebView2ProcessFailedKind.RenderProcessExited);
            Assert.Equal(1, w.RenderRecoveryAttemptsForTests);   // the second one is logged only
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Popout_browser_process_exit_closes_the_popout() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        w.HandlePlayerProcessFailedForTests(CoreWebView2ProcessFailedKind.BrowserProcessExited);
        w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);   // Close is deferred

        Assert.True(w.IsClosedForTests);
        Assert.Null(w.RenderRecoveryUrlForTests);
    });

    [Fact]
    public void Popout_non_terminal_process_failure_is_ignored() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        try
        {
            w.HandlePlayerProcessFailedForTests(CoreWebView2ProcessFailedKind.GpuProcessExited);

            Assert.False(w.IsClosedForTests);
            Assert.Null(w.RenderRecoveryUrlForTests);
        }
        finally
        {
            w.Close();
        }
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { window.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
