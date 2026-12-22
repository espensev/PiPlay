using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace PiPlay.Tests;

/// <summary>
/// A browser that loads pages when a test says so. PiPlay's own page bridges run on it, so a test decides
/// what YouTube's page lets them do and when PiPlay hears of it. What the scripts do inside a page is the
/// business of YouTubeDomBehaviorTests; here a page only keeps what they leave in it.
///
/// Like the real one, it runs scripts in the order they were sent, not before the page's thread is free, and
/// not while a navigation waits for its page: they run in whatever page is there after that. An answer and a
/// message from the page come later, each in its own order.
/// </summary>
internal sealed class StandInBrowser : StandInPage
{
    /// <summary>One document, and what PiPlay's scripts have left in it.</summary>
    private sealed class Page
    {
        public bool HasOverlay, IsEnabled, CanDrag, Saved, Pinned;
        public string? Token;
        public bool? Said;
    }

    private readonly Dictionary<string, object> _handlers = [];
    private readonly Queue<(string Script, object WhenDone)> _toRun = new();
    private readonly Queue<Action> _answers = new();
    private readonly Queue<Action> _messages = new();
    private Page _page = new();
    private string? _focusedNonce;
    private string _next = "";
    private ulong _lastNavigation;
    private bool _waitsForPage;
    private int _registered;

    /// <summary>Every address PiPlay sent the browser to.</summary>
    public List<string> Visited { get; } = [];
    /// <summary>The last of them, until its navigation begins.</summary>
    public string? NotStarted { get; private set; }
    public string Title { get; set; } = "";

    // --- What this page does with PiPlay's scripts ---

    public bool TakesDrag { get; set; } = true;
    public bool TakesFocused { get; set; } = true;
    /// <summary>It takes the script, and the script can put its buttons over the video.</summary>
    public bool ShowsFocused { get; set; } = true;
    /// <summary>The address that a playlist's page names as its first video.</summary>
    public string? FirstOfPlaylist { get; set; }

    // --- What takes its time ---

    /// <summary>The page's thread has something else to do: scripts wait.</summary>
    public bool IsBusy { get; set; }
    public bool HoldsAnswers { get; set; }
    public bool HoldsMessages { get; set; }

    /// <summary>The browser does not take scripts for the pages to come.</summary>
    public bool RefusesScripts { get; set; }
    /// <summary>The browser's process is gone.</summary>
    public bool IsDead { get; set; }
    /// <summary>What waits for a page that crashes gets no answer at all, instead of an error.</summary>
    public bool CrashesInSilence { get; set; }

    // --- What is in the page now ---

    public bool HasOverlay => _page.HasOverlay;
    public bool CanDrag => _page.CanDrag;
    public (bool Saved, bool Pinned) StarAndPin => (_page.Saved, _page.Pinned);
    /// <summary>The scripts it was sent, by what they are for.</summary>
    public List<string> Asked { get; } = [];
    /// <summary>The scripts that the page has not run yet.</summary>
    public int Waiting => _toRun.Count;
    public bool IsLoading { get; private set; }
    public bool IsWaitingForPage => _waitsForPage;

    // --- What a browser does ---

    /// <summary>A navigation begins. False when PiPlay did not let it.</summary>
    public bool Start(string? address = null, bool pressed = false)
    {
        _lastNavigation++;
        address ??= Visited[^1];
        if (address == NotStarted) NotStarted = null;
        return Allows(address, pressed);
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
        if (allowed) (_next, _waitsForPage, IsLoading) = (address, true, true);
        return allowed;
    }

    /// <summary>The page of the navigation before the last one still comes, and the last one goes on.</summary>
    public void ShowOlderContent(string address)
    {
        var next = _next;
        (_next, _lastNavigation) = (address, _lastNavigation - 1);
        ShowContent();
        (_next, _lastNavigation, _waitsForPage) = (next, _lastNavigation + 1, true);
    }

    /// <summary>The page, or the browser's own error page, takes the place of the one before.</summary>
    public void ShowContent(bool errorPage = false)
    {
        Address = _next;
        _page = new Page();
        _waitsForPage = false;
        Raise("SourceChanged", "ICoreWebView2SourceChangedEventArgs", (_, _) => null);
        Raise("ContentLoading", "ICoreWebView2ContentLoadingEventArgs",
            (member, _) => member == "get_IsErrorPage" ? errorPage ? 1 : 0 : member == "get_NavigationId" ? _lastNavigation : null);
        Settle();
    }

    /// <summary>The navigation ends. Without <see cref="ShowContent"/> before it, the page before stays.</summary>
    public void Finish(bool succeeded = true)
    {
        _waitsForPage = IsLoading = false;
        Raise("NavigationCompleted", "ICoreWebView2NavigationCompletedEventArgs",
            (member, _) => member == "get_IsSuccess" ? succeeded ? 1 : 0 : member == "get_NavigationId" ? _lastNavigation : null);
        Settle();
    }

    /// <summary>A navigation that a newer one took over from ends, as failed, and the browser says so late.</summary>
    public void FinishOlder() =>
        Raise("NavigationCompleted", "ICoreWebView2NavigationCompletedEventArgs",
            (member, _) => member == "get_IsSuccess" ? 0 : member == "get_NavigationId" ? _lastNavigation - 1 : null);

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
        Install();
        Settle();
    }

    /// <summary>The page loses the Focused controls for good, and says so or not.</summary>
    public void DropOverlay(bool says)
    {
        _page.HasOverlay = ShowsFocused = false;
        if (says) Say(false);
        Settle();
    }

    /// <summary>Someone presses one of the Focused controls in the page.</summary>
    public void PressInPage(string action)
    {
        PostPress(action);
        Settle();
    }

    public void PostPress(string action) =>
        Post(new { channel = "piplay.focused", v = 1, type = "request", nonce = _focusedNonce, documentToken = _page.Token, action });

    /// <summary>The page brings them back by itself.</summary>
    public void RestoreOverlay()
    {
        ShowsFocused = true;
        Install();
        Settle();
    }

    /// <summary>The page's process ends in the given way, and everything that was in the page with it.</summary>
    public void Fail(CoreWebView2ProcessFailedKind kind)
    {
        if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            _page = new Page();
            while (_toRun.TryDequeue(out var lost))
                if (!CrashesInSilence) _answers.Enqueue(() => Call(lost.WhenDone, unchecked((int)0x80004005), "null"));
        }
        Raise("ProcessFailed", "ICoreWebView2ProcessFailedEventArgs", (member, _) => member == "get_ProcessFailedKind"
            ? Enum.ToObject(typeof(CoreWebView2).Assembly.GetType("Microsoft.Web.WebView2.Core.Raw.COREWEBVIEW2_PROCESS_FAILED_KIND", throwOnError: true)!, (int)kind)
            : null);
        Settle();
    }

    /// <summary>The page's thread does not come free, and the browser has noticed that and says so once.</summary>
    public void Hang()
    {
        IsBusy = true;
        Fail(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive);
    }

    /// <summary>Everything that is not held back runs and arrives.</summary>
    public void Settle()
    {
        for (var quiet = 0; quiet < 3; quiet++)
        {
            if (RunScripts() | Deliver()) quiet = -1;
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);
        }
    }

    /// <summary>Runs what the page is free to run. PiPlay hears of it with <see cref="Deliver"/>.</summary>
    public bool RunScripts()
    {
        var ran = false;
        while (!IsBusy && !_waitsForPage && _toRun.TryDequeue(out var next))
        {
            var answer = AnswerScript(next.Script);
            _answers.Enqueue(() => Call(next.WhenDone, 0, answer));
            ran = true;
        }
        return ran;
    }

    public bool Deliver()
    {
        var delivered = false;
        while (!HoldsMessages && _messages.TryDequeue(out var message)) { message(); delivered = true; }
        while (!HoldsAnswers && _answers.TryDequeue(out var answer)) { answer(); delivered = true; }
        return delivered;
    }

    // --- What PiPlay's scripts do in the page ---

    private string AnswerScript(string script)
    {
        if (script.Contains("surface.configure("))
            (_page.Saved, _page.Pinned) = (Last(script, "pageSaved") == "true", Last(script, "topmost") == "true");
        if (script.Contains("surface.reportState()"))
        {
            Asked.Add("open");
            if (!TakesFocused) return "null";
            _focusedNonce = Quoted(script, "const nonce = ");
            (_page.Token, _page.Said, _page.IsEnabled) = (Quoted(script, "const documentToken = "), null, true);
            Install();
            return "true";
        }
        if (script.Contains("__piplaySurfaceDrag"))
        {
            Asked.Add("drag");
            _page.CanDrag |= TakesDrag;
            return TakesDrag ? "true" : "null";
        }
        if (script.Contains("new Event(\"piplay-focused-withdraw\")"))
        {
            Asked.Add("withdraw");
            _page.IsEnabled = _page.HasOverlay = false;
            Say(false);
            _page.Token = null;
            return "true";
        }
        if (script.Contains("surface.isShown("))
        {
            if (!_page.IsEnabled || !script.Contains($"\"{_page.Token}\"")) return "false";
            Install();
            return _page.HasOverlay ? "true" : "false";
        }
        if (FirstOfPlaylist is not null && script.Contains("ytd-playlist-header-renderer")) return JsonSerializer.Serialize(FirstOfPlaylist);
        return "null";
    }

    // The page script does this when it is told to open, after each of YouTube's own page changes and when asked.
    private void Install()
    {
        if (!_page.IsEnabled) return;
        _page.HasOverlay = ShowsFocused && new Uri(Address).AbsolutePath == "/watch";
        Say(_page.HasOverlay);
    }

    private void Say(bool active)
    {
        if (_page.Token is null || _page.Said == active) return;
        _page.Said = active;
        Post(new { channel = "piplay.focused", v = 1, type = "state", nonce = _focusedNonce, documentToken = _page.Token, active });
    }

    private void Post(object said)
    {
        var (source, message) = (Address, JsonSerializer.Serialize(said));
        _messages.Enqueue(() => Raise("WebMessageReceived", "ICoreWebView2WebMessageReceivedEventArgs",
            (member, _) => member == "get_Source" ? source : member == "TryGetWebMessageAsString" ? message : null));
    }

    private static string Last(string script, string name) =>
        Regex.Matches(script, name + @": (?<value>\w+)").Last().Groups["value"].Value;

    private static string Quoted(string script, string before) => JsonSerializer.Deserialize<string>(
        Regex.Match(script, Regex.Escape(before) + "(?<text>\"[^\"]+\")").Groups["text"].Value)!;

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
                return Title;
            case "Navigate":
                Visited.Add(NotStarted = (string)arguments[0]!);
                return null;
            case "ExecuteScript":
                _toRun.Enqueue(((string)arguments[0]!, arguments[1]!));
                return null;
            case "AddScriptToExecuteOnDocumentCreated":
                var (whenDone, id) = (arguments[1]!, $"script-{++_registered}");
                _answers.Enqueue(() => Call(whenDone, RefusesScripts ? unchecked((int)0x80004005) : 0, id));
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
