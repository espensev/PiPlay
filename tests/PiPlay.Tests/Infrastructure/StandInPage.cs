using System.Reflection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PiPlay.Tests;

/// <summary>
/// A page without a browser. It takes the place of the COM object under a real CoreWebView2, so a test
/// decides what the page answers, and sees what PiPlay does to it.
/// </summary>
internal sealed class StandInPage
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public string Address { get; set; } = "about:blank";
    public bool Muted { get; private set; }

    /// <summary>What a script returns, as the JSON that WebView2 hands over. Null: no answer yet.</summary>
    public Func<string, string?> Answer { get; set; } = _ => "null";

    /// <summary>PiPlay opens an address in this page, or loads it anew.</summary>
    public Action<string> Opens { get; set; } = _ => { };

    /// <summary>Asks again for the answer that the last script still waits for.</summary>
    public Action AnswerNow { get; private set; } = () => { };

    /// <summary>Puts this page into a browser control that was never started.</summary>
    public void OpenIn(WebView2 control)
    {
        var core = StandIn.For("ICoreWebView2_28", Core);
        var controller = StandIn.Under<CoreWebView2Controller>((method, _) => method == "get_CoreWebView2" ? core : null);
        var inner = typeof(WebView2).GetField("m_webview2Base", Any)!.GetValue(control)!;
        inner.GetType().GetField("<CoreWebView2Controller>k__BackingField", Any)!.SetValue(inner, controller);
    }

    // --- What the browser tells about a page. It reaches PiPlay only through the handlers that PiPlay attached. ---

    private readonly Dictionary<string, object> _handlers = [];
    private ulong _navigation;

    public void NavigationStarting(string uri)
    {
        _navigation++;
        Raise("NavigationStarting", (member, _) => member switch { "get_uri" => uri, "get_NavigationId" => _navigation, _ => null });
    }

    public void SourceChanged() => Raise("SourceChanged", (_, _) => null);

    /// <summary>A new document begins. It comes after the address has changed.</summary>
    public void ContentLoading(bool isErrorPage = false) => Raise("ContentLoading",
        (member, _) => member switch { "get_IsErrorPage" => isErrorPage ? 1 : 0, "get_NavigationId" => _navigation, _ => null });

    public void NavigationCompleted(bool succeeded = true) => Raise("NavigationCompleted",
        (member, _) => member switch { "get_IsSuccess" => succeeded ? 1 : 0, "get_NavigationId" => _navigation, _ => null });

    private void Raise(string what, Func<string, object?[], object?> answer)
    {
        if (!_handlers.TryGetValue(what, out var handler)) return;
        handler.GetType().GetMethod("Invoke", Any)!.Invoke(handler, [null, StandIn.For($"ICoreWebView2{what}EventArgs", answer)]);
    }

    private object? Core(string method, object?[] arguments)
    {
        if (method.StartsWith("add_")) _handlers[method[4..]] = arguments[0]!;
        switch (method)
        {
            case "get_Source":
                return Address;
            case "get_IsMuted":
                return Muted ? 1 : 0;
            case "set_IsMuted":
                Muted = (int)arguments[0]! != 0;
                return null;
            case "Navigate":
                Opens((string)arguments[0]!);
                return null;
            case "ExecuteScript":
                var (script, whenDone) = ((string)arguments[0]!, arguments[1]!);
                AnswerNow = () =>
                {
                    if (Answer(script) is { } answer) whenDone.GetType().GetMethod("Invoke", Any)!.Invoke(whenDone, [0, answer]);
                };
                AnswerNow();
                return null;
            default:
                return null;
        }
    }
}
