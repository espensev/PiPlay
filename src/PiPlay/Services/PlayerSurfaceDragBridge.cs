using Microsoft.Web.WebView2.Core;

namespace PiPlay.Services;

/// <summary>
/// WebView2 lifecycle/security side of threshold dragging from passive YouTube player pixels.
/// The injected script observes gestures; this bridge validates top-document messages and exposes a
/// capability-free event. Native movement remains owned by <see cref="PlayerWindow"/>, which also says
/// when a page has loaded and when one is left.
/// </summary>
internal sealed class PlayerSurfaceDragBridge : IDisposable
{
    private readonly CoreWebView2 _core;
    private readonly string _nonce;
    private readonly string _script;
    private string? _documentToken;   // of the page that may ask
    private Task<bool>? _answer;       // of the page that is loaded, for everyone who waits for it
    private int _page;
    private string? _scriptId;
    private bool _configurationFailureLogged;
    private bool _disposed;

    internal event EventHandler? DragRequested;

    private PlayerSurfaceDragBridge(
        CoreWebView2 core, double horizontalThresholdDip, double verticalThresholdDip)
    {
        _core = core;
        _nonce = Guid.NewGuid().ToString("N");
        _script = YouTubeDomBridge.BuildPassiveSurfaceDragScript(_nonce, horizontalThresholdDip, verticalThresholdDip);
        _core.WebMessageReceived += Core_WebMessageReceived;
    }

    internal static async Task<PlayerSurfaceDragBridge> CreateAsync(
        CoreWebView2 core,
        double horizontalThresholdDip,
        double verticalThresholdDip)
    {
        var bridge = new PlayerSurfaceDragBridge(core, horizontalThresholdDip, verticalThresholdDip);
        try
        {
            // Await registration before navigating so the script is present when that document is created,
            // ahead of YouTube's own listeners.
            bridge._scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(bridge._script);
            return bridge;
        }
        catch
        {
            bridge.Dispose();
            throw;
        }
    }

    /// <summary>Another page is on its way, or this one is gone: what it still says does not count.</summary>
    internal void Revoke()
    {
        _page++;
        _documentToken = null;
        _answer = null;
    }

    /// <summary>
    /// Let the loaded page move the window by its video. False when it does not take the script; whoever
    /// asks after that asks the page again.
    /// </summary>
    internal Task<bool> AuthorizeAsync()
    {
        if (_documentToken is not null) return Task.FromResult(true);
        if (_answer is { IsCompleted: false } running) return running;
        return _answer = AskPageAsync();
    }

    private async Task<bool> AskPageAsync()
    {
        if (_disposed || !IsCurrentTrustedDocument()) return false;
        var page = _page;
        var token = Guid.NewGuid().ToString("N");
        string? answer = null;
        Exception? failure = null;
        try
        {
            answer = await _core.ExecuteScriptAsync(OpeningScript(_script, token));
        }
        catch (Exception ex) { failure = ex; }

        if (_disposed || page != _page) return false;
        if (ScriptReturnedTrue(answer) && IsCurrentTrustedDocument())
        {
            _documentToken = token;
            return true;
        }
        LogConfigurationFailureOnce(failure);
        return false;
    }

    /// <summary>The script itself for a page older than this bridge (in any other it does nothing), and the token.</summary>
    internal static string OpeningScript(string script, string token) =>
        $"{script};\n{YouTubeDomBridge.BuildPassiveSurfaceDocumentTokenScript(token)}";

    private bool IsCurrentTrustedDocument()
    {
        try { return PlayerSurfaceDragProtocol.IsTrustedYouTubeSource(_core.Source); }
        catch { return false; }
    }

    private static bool ScriptReturnedTrue(string? result) =>
        string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);

    private void LogConfigurationFailureOnce(Exception? exception)
    {
        if (_configurationFailureLogged) return;
        _configurationFailureLogged = true;
        if (exception is null)
            Log.Error("Passive player-surface dragging could not authorize the current document.");
        else
            Log.Error("Passive player-surface dragging could not authorize the current document.", exception);
    }

    private void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed) return;

        string? json;
        try { json = e.TryGetWebMessageAsString(); }
        catch { return; }

        string? currentSource;
        try { currentSource = _core.Source; }
        catch { return; }

        if (PlayerSurfaceDragProtocol.TryParse(
                json, e.Source, currentSource, _nonce, _documentToken))
            DragRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Revoke();
        _disposed = true;

        try { _core.WebMessageReceived -= Core_WebMessageReceived; } catch { /* core teardown */ }

        if (_scriptId is not null)
        {
            try { _core.RemoveScriptToExecuteOnDocumentCreated(_scriptId); } catch { /* core teardown */ }
            _scriptId = null;
        }
    }
}
