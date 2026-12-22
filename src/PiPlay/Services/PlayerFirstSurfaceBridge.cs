using Microsoft.Web.WebView2.Core;

namespace PiPlay.Services;

internal readonly record struct PlayerFirstSurfaceAppearance(
    string AccentColor,
    bool FadeEnabled,
    int FadeDelayMs,
    bool Topmost,
    bool Maximized,
    bool PageSaved);

/// <summary>
/// Serializes Focused-surface configuration IPC. While one WebView call is in flight, subsequent
/// previews replace one pending value; a navigation suspends delivery and replays only the latest
/// value into the replacement document.
/// </summary>
internal sealed class PlayerFirstSurfaceAppearancePump : IDisposable
{
    private readonly object _gate = new();
    private readonly Func<PlayerFirstSurfaceAppearance, Task> _applyAsync;
    private readonly Action<Exception> _reportFailure;
    private PlayerFirstSurfaceAppearance _latest;
    private long _latestVersion;
    private long _processedVersion;
    private int _navigationGeneration;
    private bool _hasLatest;
    private bool _navigationReady;
    private bool _running;
    private bool _disposed;
    private bool _failureReported;

    internal PlayerFirstSurfaceAppearancePump(
        Func<PlayerFirstSurfaceAppearance, Task> applyAsync,
        Action<Exception> reportFailure)
    {
        _applyAsync = applyAsync;
        _reportFailure = reportFailure;
    }

    internal bool IsRunningForTests
    {
        get { lock (_gate) return _running; }
    }

    internal void Enqueue(PlayerFirstSurfaceAppearance appearance)
    {
        var start = false;
        lock (_gate)
        {
            if (_disposed) return;
            if (_hasLatest && _latest == appearance) return;

            _latest = appearance;
            _hasLatest = true;
            _latestVersion++;
            start = TryStartLocked();
        }

        if (start) _ = DrainAsync();
    }

    internal void NavigationStarting()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _navigationGeneration++;
            _navigationReady = false;
            // The value applied to the old document says nothing about the replacement document.
            _processedVersion = 0;
        }
    }

    internal void NavigationCompleted(bool succeeded)
    {
        var start = false;
        lock (_gate)
        {
            if (_disposed) return;
            _navigationReady = succeeded;
            if (succeeded) start = TryStartLocked();
        }

        if (start) _ = DrainAsync();
    }

    private bool TryStartLocked()
    {
        if (_running || _disposed || !_navigationReady || !_hasLatest
            || _processedVersion == _latestVersion)
        {
            return false;
        }

        _running = true;
        return true;
    }

    private async Task DrainAsync()
    {
        while (true)
        {
            PlayerFirstSurfaceAppearance appearance;
            long version;
            int navigationGeneration;
            lock (_gate)
            {
                if (_disposed || !_navigationReady || !_hasLatest
                    || _processedVersion == _latestVersion)
                {
                    _running = false;
                    return;
                }

                appearance = _latest;
                version = _latestVersion;
                navigationGeneration = _navigationGeneration;
            }

            Exception? failure = null;
            try { await _applyAsync(appearance); }
            catch (Exception ex) { failure = ex; }

            var reportFailure = false;
            var keepRunning = false;
            lock (_gate)
            {
                if (_disposed)
                {
                    _running = false;
                    return;
                }

                // An old document's completion must neither consume nor report work for the new one.
                if (_navigationReady && navigationGeneration == _navigationGeneration)
                {
                    _processedVersion = Math.Max(_processedVersion, version);
                    if (failure is not null && !_failureReported)
                    {
                        _failureReported = true;
                        reportFailure = true;
                    }
                }

                keepRunning = _navigationReady && _hasLatest
                    && _processedVersion != _latestVersion;
                if (!keepRunning) _running = false;
            }

            if (reportFailure)
            {
                try { _reportFailure(failure!); }
                catch { /* diagnostics must never break the appearance pump */ }
            }
            if (!keepRunning) return;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
    }
}

/// <summary>
/// WebView2 lifecycle and security boundary for the optional Focused watch-page presentation.
/// The page owns media controls; this bridge accepts only the closed nonce-and-document-token
/// Popout action set and keeps live appearance/state synchronized best-effort.
/// </summary>
internal sealed class PlayerFirstSurfaceBridge : IDisposable
{
    // The page's thread is busy at times; a page that says nothing for this long shows nothing either.
    private static readonly TimeSpan AnswerDeadline = TimeSpan.FromSeconds(5);

    private readonly CoreWebView2 _core;
    private readonly string _nonce;
    private readonly PlayerFirstSurfaceAppearancePump _appearancePump;
    private PlayerFirstSurfaceAppearance _latestAppearance;
    private bool _navigating;
    private bool _asking;
    private ulong? _activeNavigationId;
    private int _documentGeneration;
    private string? _pendingDocumentToken;
    private string? _activeDocumentToken;
    private string? _scriptId;
    private bool _documentConfigurationFailureLogged;
    private bool _disposed;

    internal event EventHandler<string>? ActionRequested;
    internal event Action<bool>? ActiveChanged;
    /// <summary>The document that has loaded does not take the Focused controls.</summary>
    internal event Action? Refused;

    /// <summary>Whether the next document gets the Focused controls once it has loaded.</summary>
    internal bool OpensOnNextPage { get; set; } = true;

    private PlayerFirstSurfaceBridge(
        CoreWebView2 core, PlayerFirstSurfaceAppearance appearance, ulong? runningNavigation)
    {
        _activeNavigationId = runningNavigation;
        _navigating = runningNavigation is not null;
        _core = core;
        _nonce = Guid.NewGuid().ToString("N");
        _latestAppearance = appearance;
        _appearancePump = new PlayerFirstSurfaceAppearancePump(
            ApplyAppearanceAsync,
            ex => Log.Error("Failed to refresh the Focused popout surface.", ex));
        _appearancePump.Enqueue(appearance);
        _core.WebMessageReceived += Core_WebMessageReceived;
        _core.NavigationStarting += Core_NavigationStarting;
        _core.NavigationCompleted += Core_NavigationCompleted;
    }

    /// <param name="runningNavigation">The navigation under way, whose start this bridge has not heard.</param>
    internal static async Task<PlayerFirstSurfaceBridge> CreateAsync(
        CoreWebView2 core, PlayerFirstSurfaceAppearance appearance, ulong? runningNavigation = null)
    {
        var bridge = new PlayerFirstSurfaceBridge(core, appearance, runningNavigation);
        try
        {
            // Registration must finish before navigation so Focused layout is present for the
            // first watch document, not merely later SPA transitions.
            bridge._scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(bridge.SurfaceScript());
            return bridge;
        }
        catch
        {
            bridge.Dispose();
            throw;
        }
    }

    internal void ApplyAppearance(PlayerFirstSurfaceAppearance appearance)
    {
        if (_disposed) return;
        _latestAppearance = appearance;
        _appearancePump.Enqueue(_latestAppearance);
    }

    private string SurfaceScript() => YouTubeDomBridge.BuildPlayerFirstSurfaceScript(
        _nonce, _latestAppearance.AccentColor, _latestAppearance.FadeEnabled, _latestAppearance.FadeDelayMs,
        _latestAppearance.Topmost, _latestAppearance.Maximized, _latestAppearance.PageSaved);

    /// <summary>Open the Focused controls in the loaded document. One that still loads gets them once it has.</summary>
    internal async Task ActivateLiveDocumentAsync()
    {
        if (_disposed) return;
        OpensOnNextPage = true;
        if (_navigating || !IsCurrentTrustedDocument()) return;
        await AuthorizeCompletedDocumentAsync(_activeNavigationId, true);
    }

    /// <summary>
    /// Ask the page itself whether the Focused controls are there. Null when it has none to show yet, or
    /// when another document or a newer try took over meanwhile.
    /// </summary>
    internal async Task<bool?> IsShownAsync()
    {
        if (_disposed || _navigating || _asking || _activeDocumentToken is not { } token) return null;
        _asking = true;
        string? answer = null;
        try
        {
            answer = await _core.ExecuteScriptAsync(YouTubeDomBridge.BuildPlayerFirstShownScript(token))
                .WaitAsync(AnswerDeadline);
        }
        catch { /* a page that cannot answer shows no controls */ }
        finally { _asking = false; }
        return _activeDocumentToken == token ? ScriptReturnedTrue(answer) : null;
    }

    internal async Task DeactivateLiveDocumentAsync()
    {
        if (_disposed) return;
        OpensOnNextPage = false;
        _documentGeneration++;
        _appearancePump.NavigationStarting();
        _activeDocumentToken = null;
        _pendingDocumentToken = null;
        try
        {
            _ = await _core.ExecuteScriptAsync(YouTubeDomBridge.BuildDeactivatePlayerFirstSurfaceScript());
        }
        catch
        {
            // best-effort; native strip recovery already handles Standard display
        }
    }

    private Task ApplyAppearanceAsync(PlayerFirstSurfaceAppearance appearance) =>
        _core.ExecuteScriptAsync(ConfigurationScript(appearance));

    internal static string ConfigurationScript(PlayerFirstSurfaceAppearance appearance) =>
        YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
            appearance.AccentColor, appearance.FadeEnabled,
            appearance.FadeDelayMs, appearance.Topmost, appearance.Maximized, appearance.PageSaved);

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // PlayerWindow's navigation policy is registered first and marks blocked navigations.
        if (e.Cancel) return;
        _documentGeneration++;
        _activeNavigationId = e.NavigationId;
        _navigating = true;
        _activeDocumentToken = null;
        _pendingDocumentToken = null;
        _appearancePump.NavigationStarting();
    }

    private void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_disposed || _activeNavigationId != e.NavigationId) return;
        _navigating = false;
        if (OpensOnNextPage) _ = AuthorizeCompletedDocumentAsync(e.NavigationId, e.IsSuccess);
    }

    private async Task AuthorizeCompletedDocumentAsync(ulong? navigationId, bool succeeded)
    {
        var generation = _documentGeneration;
        var token = _pendingDocumentToken = Guid.NewGuid().ToString("N");
        if (!succeeded || !IsCurrentTrustedDocument())
        {
            if (IsDocumentCurrent(navigationId, generation, token)) _pendingDocumentToken = null;
            _appearancePump.NavigationCompleted(succeeded: false);
            return;
        }

        try
        {
            // A document older than this bridge does not have the script; in any other it does nothing.
            await _core.ExecuteScriptAsync(SurfaceScript());
            if (!IsDocumentCurrent(navigationId, generation, token) || !IsCurrentTrustedDocument()) return;
            var authorizationResult = await _core.ExecuteScriptAsync(
                YouTubeDomBridge.BuildPlayerFirstDocumentTokenScript(token));
            if (!IsDocumentCurrent(navigationId, generation, token)) return;
            if (!IsCurrentTrustedDocument() || !ScriptReturnedTrue(authorizationResult))
            {
                Refuse(null);
                return;
            }

            // The authorization script itself never posts. Publish the host-side token only after
            // ExecuteScript confirms installation, then explicitly request the recovery handshake.
            _activeDocumentToken = token;
            var stateResult = await _core.ExecuteScriptAsync(
                YouTubeDomBridge.BuildPlayerFirstStateRequestScript());
            if (!IsDocumentCurrent(navigationId, generation, token)) return;
            if (!IsCurrentTrustedDocument() || !ScriptReturnedTrue(stateResult))
            {
                Refuse(null);
                return;
            }

            _pendingDocumentToken = null;
            _appearancePump.NavigationCompleted(succeeded: true);
        }
        catch (Exception ex)
        {
            if (!IsDocumentCurrent(navigationId, generation, token)) return;
            // If authorization itself failed, revoke the capability. If only the state request
            // failed, revocation is still the conservative choice and recovery chrome stays live.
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
        _appearancePump.NavigationCompleted(succeeded: false);
    }

    private void Refuse(Exception? exception)
    {
        RevokeCurrentDocument();
        LogDocumentConfigurationFailureOnce(exception);
        Refused?.Invoke();
    }

    private void LogDocumentConfigurationFailureOnce(Exception? exception)
    {
        if (_documentConfigurationFailureLogged || _disposed) return;
        _documentConfigurationFailureLogged = true;
        if (exception is null)
            Log.Error("Focused popout controls could not authorize the current document.");
        else
            Log.Error("Focused popout controls could not authorize the current document.", exception);
    }

    private void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed) return;

        string? json;
        string? currentSource;
        try
        {
            json = e.TryGetWebMessageAsString();
            currentSource = _core.Source;
        }
        catch
        {
            return;
        }

        if (PlayerFirstSurfaceProtocol.TryParse(
                json, e.Source, currentSource, _nonce, _activeDocumentToken,
                out var action) && action is not null)
        {
            ActionRequested?.Invoke(this, action);
            return;
        }

        if (PlayerFirstSurfaceProtocol.TryParseState(
                json, e.Source, currentSource, _nonce, _activeDocumentToken, out var active))
            ActiveChanged?.Invoke(active);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _documentGeneration++;
        _activeDocumentToken = null;
        _pendingDocumentToken = null;
        _disposed = true;
        _appearancePump.Dispose();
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
