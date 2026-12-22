using System.Reflection;
using Microsoft.Web.WebView2.Core;

namespace PiPlay.Tests;

/// <summary>
/// Stands in for a COM object of WebView2, under the class that wraps it. The COM interfaces are missing
/// from the package's reference assembly, hence the names.
/// </summary>
internal class StandIn : DispatchProxy
{
    private Func<string, object?[], object?> _answer = null!;

    /// <param name="answer">Gets the member, such as get_IsSuccess, and its arguments. Null is the default value.</param>
    public static object For(string comInterface, Func<string, object?[], object?> answer)
    {
        var type = typeof(CoreWebView2).Assembly.GetType($"Microsoft.Web.WebView2.Core.Raw.{comInterface}", throwOnError: true)!;
        var it = (StandIn)Create(type, typeof(StandIn));
        it._answer = answer;
        return it;
    }

    /// <summary>A WebView2 class, such as an event's arguments, with a stand-in under it.</summary>
    public static T Under<T>(Func<string, object?[], object?> answer) =>
        (T)Activator.CreateInstance(typeof(T), BindingFlags.Instance | BindingFlags.NonPublic, null,
            [For("I" + typeof(T).Name, answer)], null)!;

    protected override object? Invoke(MethodInfo? method, object?[]? arguments)
    {
        var result = _answer(method!.Name, arguments ?? []);
        // An out parameter, such as the token of an event, must not stay null.
        foreach (var p in method.GetParameters())
            if (p.IsOut && p.ParameterType.GetElementType() is { IsValueType: true } type) arguments![p.Position] ??= Activator.CreateInstance(type);
        return result is null && method.ReturnType.IsValueType && method.ReturnType != typeof(void)
            ? Activator.CreateInstance(method.ReturnType) : result;
    }
}
