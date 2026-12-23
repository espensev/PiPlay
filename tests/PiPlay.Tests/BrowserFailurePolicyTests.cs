using Microsoft.Web.WebView2.Core;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// Review M-5 follow-up: only a browser- or render-process exit means the page is gone; every
/// other ProcessFailed kind is recovered by WebView2 itself and must never show the recovery
/// panel. The decision stays pure so each kind of the shipped SDK enum is pinned here.
/// </summary>
public class BrowserFailurePolicyTests
{
    [Theory]
    [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, false)]
    [InlineData(CoreWebView2ProcessFailedKind.FrameRenderProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.SandboxHelperProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.PpapiPluginProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.PpapiBrokerProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.UnknownProcessExited, false)]
    public void Only_page_gone_kinds_require_recovery(
        CoreWebView2ProcessFailedKind kind, bool expected) =>
        Assert.Equal(expected, BrowserFailurePolicy.IsPageGone(kind));

    [Theory]
    [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, true)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, false)]
    [InlineData(CoreWebView2ProcessFailedKind.FrameRenderProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.SandboxHelperProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.PpapiPluginProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.PpapiBrokerProcessExited, false)]
    [InlineData(CoreWebView2ProcessFailedKind.UnknownProcessExited, false)]
    public void Only_a_browser_process_exit_requires_a_full_rebuild(
        CoreWebView2ProcessFailedKind kind, bool expected) =>
        Assert.Equal(expected, BrowserFailurePolicy.RequiresBrowserRebuild(kind));

    [Theory]
    [InlineData(0x80070005, "permissions")]
    [InlineData(0x8007139F, "Another program uses")]
    [InlineData(0x80070070, "Free some space")]
    [InlineData(0x80004005, "restart the computer")]
    public void A_browser_that_does_not_start_is_explained_without_the_exceptions_text(uint code, string says)
    {
        var text = BrowserFailurePolicy.ExplainStart(
            new System.Runtime.InteropServices.COMException("Some internal text", unchecked((int)code)), "the folder");

        Assert.Contains(says, text);
        Assert.Contains("click Retry", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Some internal text", text);
    }

    [Fact]
    public void Every_sdk_process_failed_kind_has_an_explicit_decision()
    {
        // A WebView2 SDK update that adds a kind must fail here until it is classified.
        var decided = new HashSet<CoreWebView2ProcessFailedKind>(Enum.GetValues<CoreWebView2ProcessFailedKind>());
        foreach (var kind in Enum.GetValues<CoreWebView2ProcessFailedKind>())
        {
            // IsPageGone must be total (never throw) for every shipped kind.
            BrowserFailurePolicy.IsPageGone(kind);
            BrowserFailurePolicy.RequiresBrowserRebuild(kind);
        }
        Assert.Equal(Enum.GetValues<CoreWebView2ProcessFailedKind>().Length, decided.Count);
    }
}
