using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace PiPlay.Tests;

/// <summary>
/// A browser that loads pages when a test says so. PiPlay's own page bridges run on it, so a test decides
/// what YouTube's page lets them do, and sees what the window makes of it. What the page scripts do inside
/// a page is the business of YouTubeDomBehaviorTests; here they only answer.
/// </summary>
internal sealed class StandInBrowser : StandInPage
{
    private readonly Dictionary<string, object> _handlers = [];
    private ulong _lastNavigation;
    private int _scripts;

    // The Focused controls in the page that is loaded now.
    private string? _focusedNonce;
    private string? _focusedToken;

    public StandInBrowser() => Answer = AnswerScript;

    /// <summary>Every address PiPlay sent the browser to.</summary>
    public List<string> Visited { get; } = [];

    /// <summary>What this page does with PiPlay's scripts.</summary>
    public bool TakesFocused { get; set; } = true;
    public bool ShowsFocused { get; set; } = true;
    public bool TakesDrag { get; set; } = true;
    /// <summary>The page is busy: scripts wait for an answer.</summary>
    public bool IsStuck { get; set; }
    /// <summary>The browser does not take scripts for the pages to come.</summary>
    public bool RefusesScripts { get; set; }
    /// <summary>The browser's process is gone.</summary>
    public bool IsDead { get; set; }

    /// <summary>PiPlay's Focused controls are in the page, over its video.</summary>
    public bool HasOverlay { get; private set; }
    public int OverlayTries { get; private set; }

    // --- What a browser does ---

    /// <summary>A navigation begins. False when PiPlay did not let it.</summary>
    public bool Start(string? address = null, bool pressed = false)
    {
        _lastNavigation++;
        return Allows(address ?? Visited[^1], pressed);
    }

    /// <summary>The server sends the navigation that runs on to another address.</summary>
    public bool Redirect(string address) => Allows(address, pressed: false);

    private bool Allows(string address, bool pressed)
    {
        var allowed = true;
        Raise("NavigationStarting", "ICoreWebView2NavigationStartingEventArgs", (member, arguments) =>
        {
            switch (member)
            {
                case "get_uri": return address;
                case "get_NavigationId": return _lastNavigation;
                case "get_IsUserInitiated": return pressed ? 1 : 0;
                case "get_Cancel": return allowed ? 0 : 1;
                case "set_Cancel": allowed = (int)arguments[0]! == 0; return null;
                default: return null;
            }
        });
        if (allowed) _next = address;
        return allowed;
    }

    private string _next = "";

    /// <summary>The page, or the browser's own error page, takes the place of the one before.</summary>
    public void ShowContent(bool errorPage = false)
    {
        Address = _next;
        HasOverlay = false;
        (_focusedNonce, _focusedToken) = (null, null);
        Raise("SourceChanged", "ICoreWebView2SourceChangedEventArgs", (_, _) => null);
        Raise("ContentLoading", "ICoreWebView2ContentLoadingEventArgs",
            (member, _) => member == "get_IsErrorPage" ? errorPage ? 1 : 0 : member == "get_NavigationId" ? _lastNavigation : null);
    }

    public void Finish(bool succeeded = true)
    {
        Raise("NavigationCompleted", "ICoreWebView2NavigationCompletedEventArgs",
            (member, _) => member == "get_IsSuccess" ? succeeded ? 1 : 0 : member == "get_NavigationId" ? _lastNavigation : null);
        Settle();
    }

    /// <summary>The page PiPlay asked for last, or this one, loads from beginning to end.</summary>
    public void Load(string? address = null)
    {
        Start(address);
        ShowContent();
        Finish();
    }

    /// <summary>YouTube goes to another page without loading one.</summary>
    public void MoveTo(string address)
    {
        Address = address;
        Raise("SourceChanged", "ICoreWebView2SourceChangedEventArgs", (_, _) => null);
        Settle();
    }

    /// <summary>The page loses the Focused controls, and says so or not.</summary>
    public void DropOverlay(bool says)
    {
        HasOverlay = false;
        ShowsFocused = false;
        if (says) Say(active: false);
        Settle();
    }

    /// <summary>The page brings them back by itself.</summary>
    public void RestoreOverlay()
    {
        ShowsFocused = true;
        HasOverlay = true;
        Say(active: true);
        Settle();
    }

    public void Settle()
    {
        for (var i = 0; i < 20; i++) Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);
    }

    // --- What PiPlay's scripts find in the page ---

    private string? AnswerScript(string script)
    {
        if (IsStuck) return null;
        if (script.Contains("const STYLE_ID"))
        {
            _focusedNonce ??= Regex.Match(script, "const nonce = \"(?<nonce>[^\"]+)\"").Groups["nonce"].Value;
            return "null";
        }
        if (script.Contains("__piplaySurfaceDrag") && script.Contains("authorizeDocument(documentToken)"))
            return TakesDrag ? "true" : "false";
        if (script.Contains("__piplayFocusedSurface") && script.Contains("authorizeDocument(documentToken)"))
        {
            if (!TakesFocused) return "false";
            _focusedToken = JsonSerializer.Deserialize<string>(Regex.Match(script, "documentToken = (?<token>\"[^\"]+\")").Groups["token"].Value);
            return "true";
        }
        if (script.Contains("surface.reportState()"))
        {
            OverlayTries++;
            HasOverlay = ShowsFocused;
            Say(HasOverlay);
            return "true";
        }
        if (script.Contains("surface.isShown("))
            return HasOverlay && script.Contains($"\"{_focusedToken}\"") ? "true" : "false";
        if (script.Contains("surface.deactivate()")) HasOverlay = false;
        return "null";
    }

    private void Say(bool active)
    {
        if (_focusedToken is null) return;
        var message = JsonSerializer.Serialize(new
        {
            channel = "piplay.focused", v = 1, type = "state", nonce = _focusedNonce, documentToken = _focusedToken, active,
        });
        Raise("WebMessageReceived", "ICoreWebView2WebMessageReceivedEventArgs",
            (member, _) => member == "get_Source" ? Address : member == "TryGetWebMessageAsString" ? message : null);
    }

    // --- The COM object ---

    protected override object? Core(string method, object?[] arguments)
    {
        if (IsDead) throw new InvalidOperationException("The browser is gone.");
        if (method.StartsWith("add_", StringComparison.Ordinal))
        {
            _handlers[method[4..]] = arguments[0]!;
            arguments[1] = Activator.CreateInstance(
                typeof(CoreWebView2).Assembly.GetType("Microsoft.Web.WebView2.Core.Raw.EventRegistrationToken", throwOnError: true)!);
            return null;
        }
        if (method.StartsWith("remove_", StringComparison.Ordinal)) return null;
        switch (method)
        {
            case "get_Settings":
                return StandIn.For("ICoreWebView2Settings", (_, _) => null);
            case "get_DocumentTitle":
                return "";
            case "Navigate":
                Visited.Add((string)arguments[0]!);
                return null;
            case "AddScriptToExecuteOnDocumentCreated":
                Call(arguments[1]!, RefusesScripts ? unchecked((int)0x80004005) : 0, $"script-{++_scripts}");
                return null;
            default:
                return base.Core(method, arguments);
        }
    }

    private void Raise(string name, string argumentsInterface, Func<string, object?[], object?> answer)
    {
        if (_handlers.TryGetValue(name, out var handler)) Call(handler, null, StandIn.For(argumentsInterface, answer));
    }

    private static void Call(object handler, params object?[] arguments) =>
        handler.GetType().GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(handler, arguments);
}
