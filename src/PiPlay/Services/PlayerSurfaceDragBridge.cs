using Microsoft.Web.WebView2.Core;

namespace PiPlay.Services;

/// <summary>
/// WebView2 lifecycle/security side of threshold dragging from passive YouTube player pixels.
/// The injected script observes gestures; this bridge validates top-document messages and exposes a
/// capability-free event. Native movement remains owned by <see cref="PlayerWindow"/>.
/// </summary>
internal sealed class PlayerSurfaceDragBridge : IDisposable
{
    private readonly CoreWebView2 _core;
    private readonly string _nonce;
    private readonly string _script;
    private ulong? _activeNavigationId;
    private bool _navigating;
    private int _documentGeneration;
    private string? _pendingDocumentToken;
    private string? _activeDocumentToken;
    private string? _scriptId;
    private bool _available;
    private bool _configurationFailureLogged;
    private bool _disposed;

    internal event EventHandler? DragRequested;
    internal event Action<bool>? AvailabilityChanged;
    /// <summary>The document that has loaded does not take the drag script.</summary>
    internal event Action? Refused;

    private PlayerSurfaceDragBridge(
        CoreWebView2 core, double horizontalThresholdDip, double verticalThresholdDip, ulong? runningNavigation)
    {
        _core = core;
        _nonce = Guid.NewGuid().ToString("N");
        _script = YouTubeDomBridge.BuildPassiveSurfaceDragScript(_nonce, horizontalThresholdDip, verticalThresholdDip);
        _activeNavigationId = runningNavigation;
        _navigating = runningNavigation is not null;
        _pendingDocumentToken = Guid.NewGuid().ToString("N");
        _core.WebMessageReceived += Core_WebMessageReceived;
        _core.NavigationStarting += Core_NavigationStarting;
        _core.NavigationCompleted += Core_NavigationCompleted;
    }

    /// <param name="runningNavigation">The navigation under way, whose start this bridge has not heard.</param>
    internal static async Task<PlayerSurfaceDragBridge> CreateAsync(
        CoreWebView2 core,
        double horizontalThresholdDip,
        double verticalThresholdDip,
        ulong? runningNavigation = null)
    {
        var bridge = new PlayerSurfaceDragBridge(
            core, horizontalThresholdDip, verticalThresholdDip, runningNavigation);
        try
        {
            // Await registration before navigating so the script is present when that document is created.
            bridge._scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(bridge._script);
            return bridge;
        }
        catch
        {
            bridge.Dispose();
            throw;
        }
    }

    private void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e) =>
        HandleMessage(e);

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // PlayerWindow's allowlist handler is registered first and marks rejected navigations.
        if (_disposed || e.Cancel) return;
        _documentGeneration++;
        _activeNavigationId = e.NavigationId;
        _navigating = true;
        _activeDocumentToken = null;
        _pendingDocumentToken = Guid.NewGuid().ToString("N");
        SetAvailability(false);
    }

    private void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_disposed || _activeNavigationId != e.NavigationId) return;
        _navigating = false;
        _ = AuthorizeCompletedDocumentAsync(e.NavigationId, e.IsSuccess);
    }

    /// <summary>Make dragging work in the loaded document, if it does not yet.</summary>
    internal async Task AuthorizeLiveDocumentAsync()
    {
        if (_disposed || _navigating || _available) return;
        _pendingDocumentToken = Guid.NewGuid().ToString("N");
        await AuthorizeCompletedDocumentAsync(_activeNavigationId, succeeded: true);
    }

    private async Task AuthorizeCompletedDocumentAsync(ulong? navigationId, bool succeeded)
    {
        var generation = _documentGeneration;
        var token = _pendingDocumentToken;
        if (!succeeded || string.IsNullOrEmpty(token) || !IsCurrentTrustedDocument())
        {
            if (IsDocumentCurrent(navigationId, generation, token)) _pendingDocumentToken = null;
            return;
        }

        try
        {
            // A document older than this bridge does not have the script; in any other it does nothing.
            await _core.ExecuteScriptAsync(_script);
            if (!IsDocumentCurrent(navigationId, generation, token)) return;
            var result = await _core.ExecuteScriptAsync(
                YouTubeDomBridge.BuildPassiveSurfaceDocumentTokenScript(token));
            if (!IsDocumentCurrent(navigationId, generation, token)) return;

            if (!IsCurrentTrustedDocument() || !ScriptReturnedTrue(result))
            {
                Refuse(null);
                return;
            }

            _activeDocumentToken = token;
            _pendingDocumentToken = null;
            SetAvailability(true);
        }
        catch (Exception ex)
        {
            if (!IsDocumentCurrent(navigationId, generation, token)) return;
            Refuse(ex);
        }
    }

    private bool IsDocumentCurrent(ulong? navigationId, int generation, string? token) =>
        !_disposed
        && _activeNavigationId == navigationId
        && _documentGeneration == generation
        && !string.IsNullOrEmpty(token)
        && string.Equals(_pendingDocumentToken, token, StringComparison.Ordinal);

    private bool IsCurrentTrustedDocument()
    {
        try { return PlayerSurfaceDragProtocol.IsTrustedYouTubeSource(_core.Source); }
        catch { return false; }
    }

    private static bool ScriptReturnedTrue(string? result) =>
        string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);

    private void RevokeCurrentDocument()
    {
        _activeDocumentToken = null;
        _pendingDocumentToken = null;
        SetAvailability(false);
    }

    private void Refuse(Exception? exception)
    {
        RevokeCurrentDocument();
        LogConfigurationFailureOnce(exception);
        Refused?.Invoke();
    }

    private void SetAvailability(bool available)
    {
        if (_available == available) return;
        _available = available;
        AvailabilityChanged?.Invoke(available);
    }

    private void LogConfigurationFailureOnce(Exception? exception)
    {
        if (_configurationFailureLogged || _disposed) return;
        _configurationFailureLogged = true;
        if (exception is null)
            Log.Error("Passive player-surface dragging could not authorize the current document.");
        else
            Log.Error("Passive player-surface dragging could not authorize the current document.", exception);
    }

    private void HandleMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed) return;

        string? json;
        try { json = e.TryGetWebMessageAsString(); }
        catch { return; }

        string? currentSource;
        try { currentSource = _core.Source; }
        catch { return; }

        if (PlayerSurfaceDragProtocol.TryParse(
                json, e.Source, currentSource, _nonce, _activeDocumentToken))
            DragRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _documentGeneration++;
        _activeDocumentToken = null;
        _pendingDocumentToken = null;
        SetAvailability(false);
        _disposed = true;

        try { _core.WebMessageReceived -= Core_WebMessageReceived; } catch { /* core teardown */ }
        try { _core.NavigationStarting -= Core_NavigationStarting; } catch { /* core teardown */ }
        try { _core.NavigationCompleted -= Core_NavigationCompleted; } catch { /* core teardown */ }

        if (_scriptId is not null)
        {
            try { _core.RemoveScriptToExecuteOnDocumentCreated(_scriptId); } catch { /* core teardown */ }
            _scriptId = null;
        }
    }
}
