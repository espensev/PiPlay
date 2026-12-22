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
/// Popout action set and keeps live appearance/state synchronized best-effort. The window says when to
/// open the controls and when they must go. The browser runs scripts in the order they are sent, so the
/// last of those two words is the one that holds, however late the page gets to it.
/// </summary>
internal sealed class PlayerFirstSurfaceBridge : IDisposable
{
    // The page's thread is busy at times; a page that says nothing for this long shows nothing either.
    private static readonly TimeSpan AnswerDeadline = TimeSpan.FromSeconds(5);

    private readonly CoreWebView2 _core;
    private readonly TimeProvider _time;
    private readonly string _nonce;
    private readonly PlayerFirstSurfaceAppearancePump _appearancePump;
    private PlayerFirstSurfaceAppearance _latestAppearance;
    private string? _documentToken;   // new with every opening: only what the page says with this one counts
    private bool _checking;
    private string? _scriptId;
    private bool _documentConfigurationFailureLogged;
    private bool _disposed;

    internal event EventHandler<string>? ActionRequested;
    internal event Action<bool>? ActiveChanged;

    /// <summary>The page was told to open the controls, and not since then to take them away.</summary>
    internal bool MayBeInPage { get; private set; }

    private PlayerFirstSurfaceBridge(CoreWebView2 core, PlayerFirstSurfaceAppearance appearance, TimeProvider time)
    {
        _core = core;
        _time = time;
        _nonce = Guid.NewGuid().ToString("N");
        _latestAppearance = appearance;
        _appearancePump = new PlayerFirstSurfaceAppearancePump(
            ApplyAppearanceAsync,
            ex => Log.Error("Failed to refresh the Focused popout surface.", ex));
        _appearancePump.Enqueue(appearance);
        _core.WebMessageReceived += Core_WebMessageReceived;
    }

    internal static async Task<PlayerFirstSurfaceBridge> CreateAsync(
        CoreWebView2 core, PlayerFirstSurfaceAppearance appearance, TimeProvider time)
    {
        var bridge = new PlayerFirstSurfaceBridge(core, appearance, time);
        try
        {
            // Pages to come get the script before their own ones. It shows nothing until it is told to.
            bridge._scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                SurfaceScript(bridge._nonce, appearance));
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

    /// <summary>Another page is on its way, or this one is gone: what it still says does not count.</summary>
    internal void Revoke()
    {
        _documentToken = null;
        _appearancePump.NavigationStarting();
    }

    /// <summary>
    /// Open the controls in the loaded page, as things are now. False when it does not take them, and when
    /// something newer took over before it had answered. A page that has no player yet opens them once it has.
    /// </summary>
    internal async Task<bool> OpenAsync(PlayerFirstSurfaceAppearance appearance)
    {
        if (_disposed) return false;
        ApplyAppearance(appearance);
        Revoke();
        var token = _documentToken = Guid.NewGuid().ToString("N");
        string? answer = null;
        Exception? failure = null;
        try
        {
            if (IsCurrentTrustedDocument())
            {
                MayBeInPage = true;
                answer = await _core.ExecuteScriptAsync(OpeningScript(_nonce, _latestAppearance, token));
            }
        }
        catch (Exception ex) { failure = ex; }

        if (_documentToken != token) return false;
        if (ScriptReturnedTrue(answer) && IsCurrentTrustedDocument())
        {
            _appearancePump.NavigationCompleted(succeeded: true);   // what has changed since the page was asked
            return true;
        }
        Revoke();
        LogDocumentConfigurationFailureOnce(failure);
        return false;
    }

    /// <summary>
    /// Take the controls out of the page. An opening that still waits there runs before this, so nothing of
    /// it stays.
    /// </summary>
    internal async Task WithdrawAsync()
    {
        if (_disposed) return;
        Revoke();
        MayBeInPage = false;
        try { await _core.ExecuteScriptAsync(YouTubeDomBridge.BuildDeactivatePlayerFirstSurfaceScript()); }
        catch { /* the page is gone, and its controls with it */ }
    }

    /// <summary>
    /// Ask the page itself whether the Focused controls are there. Null when it was not told to open them, or
    /// when another page or a newer try took over meanwhile.
    /// </summary>
    internal async Task<bool?> IsShownAsync()
    {
        if (_checking || _documentToken is not { } token) return null;
        _checking = true;
        string? answer = null;
        try
        {
            answer = await _core.ExecuteScriptAsync(YouTubeDomBridge.BuildPlayerFirstShownScript(token))
                .WaitAsync(AnswerDeadline, _time);
        }
        catch { /* a page that cannot answer shows no controls */ }
        finally { _checking = false; }
        return _documentToken == token ? ScriptReturnedTrue(answer) : null;
    }

    private Task ApplyAppearanceAsync(PlayerFirstSurfaceAppearance appearance) =>
        _core.ExecuteScriptAsync(ConfigurationScript(appearance));

    private static string SurfaceScript(string nonce, PlayerFirstSurfaceAppearance appearance) =>
        YouTubeDomBridge.BuildPlayerFirstSurfaceScript(
            nonce, appearance.AccentColor, appearance.FadeEnabled,
            appearance.FadeDelayMs, appearance.Topmost, appearance.Maximized, appearance.PageSaved);

    internal static string ConfigurationScript(PlayerFirstSurfaceAppearance appearance) =>
        YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
            appearance.AccentColor, appearance.FadeEnabled,
            appearance.FadeDelayMs, appearance.Topmost, appearance.Maximized, appearance.PageSaved);

    /// <summary>
    /// All of it in one script, so the page does it as a whole or not at all: the script for a page older
    /// than this bridge (in any other it does nothing), what changed since then, so that the star and the Pin
    /// are right from the first moment, the token, and the order to open.
    /// </summary>
    internal static string OpeningScript(string nonce, PlayerFirstSurfaceAppearance appearance, string token) =>
        string.Join(";\n",
            SurfaceScript(nonce, appearance),
            ConfigurationScript(appearance),
            YouTubeDomBridge.BuildPlayerFirstDocumentTokenScript(token),
            YouTubeDomBridge.BuildPlayerFirstStateRequestScript());

    private bool IsCurrentTrustedDocument()
    {
        try { return PlayerSurfaceDragProtocol.IsTrustedYouTubeSource(_core.Source); }
        catch { return false; }
    }

    private static bool ScriptReturnedTrue(string? result) =>
        string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);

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
                json, e.Source, currentSource, _nonce, _documentToken,
                out var action) && action is not null)
        {
            ActionRequested?.Invoke(this, action);
            return;
        }

        if (PlayerFirstSurfaceProtocol.TryParseState(
                json, e.Source, currentSource, _nonce, _documentToken, out var active))
            ActiveChanged?.Invoke(active);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _documentToken = null;
        _disposed = true;
        _appearancePump.Dispose();
        try { _core.WebMessageReceived -= Core_WebMessageReceived; } catch { /* core teardown */ }
        if (_scriptId is not null)
        {
            try { _core.RemoveScriptToExecuteOnDocumentCreated(_scriptId); } catch { /* core teardown */ }
            _scriptId = null;
        }
    }
}
