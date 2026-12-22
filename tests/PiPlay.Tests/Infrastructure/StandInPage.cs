using System.Reflection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PiPlay.Tests;

/// <summary>
/// A page without a browser. It takes the place of the COM object under a real CoreWebView2, so a test
/// decides what the page answers, and sees what PiPlay does to it. The COM interfaces are missing from
/// the package's reference assembly, hence the names.
/// </summary>
internal sealed class StandInPage
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public string Address { get; set; } = "about:blank";
    public bool Muted { get; private set; }

    /// <summary>What a script returns, as the JSON that WebView2 hands over.</summary>
    public Func<string, string> Answer { get; set; } = _ => "null";

    /// <summary>Puts this page into a browser control that was never started.</summary>
    public void OpenIn(WebView2 control)
    {
        var core = StandIn.For("ICoreWebView2_28", Core);
        var controller = Activator.CreateInstance(typeof(CoreWebView2Controller), Any, binder: null,
            args: [StandIn.For("ICoreWebView2Controller", (method, _) => method == "get_CoreWebView2" ? core : null)], culture: null);
        var inner = typeof(WebView2).GetField("m_webview2Base", Any)!.GetValue(control)!;
        inner.GetType().GetField("<CoreWebView2Controller>k__BackingField", Any)!.SetValue(inner, controller);
    }

    private object? Core(string method, object?[] arguments)
    {
        switch (method)
        {
            case "get_Source":
                return Address;
            case "get_IsMuted":
                return Muted ? 1 : 0;
            case "set_IsMuted":
                Muted = (int)arguments[0]! != 0;
                return null;
            case "ExecuteScript":
                var (script, whenDone) = ((string)arguments[0]!, arguments[1]!);
                whenDone.GetType().GetMethod("Invoke", Any)!.Invoke(whenDone, [0, Answer(script)]);
                return null;
            default:
                return null;
        }
    }

    private class StandIn : DispatchProxy
    {
        private Func<string, object?[], object?> _answer = null!;

        public static object For(string comInterface, Func<string, object?[], object?> answer)
        {
            var type = typeof(CoreWebView2).Assembly.GetType($"Microsoft.Web.WebView2.Core.Raw.{comInterface}", throwOnError: true)!;
            var it = (StandIn)Create(type, typeof(StandIn));
            it._answer = answer;
            return it;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
        {
            var result = _answer(method!.Name, arguments ?? []);
            return result is null && method.ReturnType.IsValueType && method.ReturnType != typeof(void)
                ? Activator.CreateInstance(method.ReturnType) : result;
        }
    }
}
