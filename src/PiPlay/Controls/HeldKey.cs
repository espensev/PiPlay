using System.Windows.Input;
using System.Windows.Interop;

namespace PiPlay.Controls;

internal static class HeldKey
{
    private const int WasDownBefore = 0x40000000;

    /// <summary>
    /// Windows repeats a key that stays down, also into the dialog it opened or the window behind the one it
    /// closed. That is no second press. IsRepeat does not tell for a key that went down or came up in another
    /// program, so the message decides where there is one.
    /// </summary>
    public static bool IsHeld(this KeyEventArgs e)
    {
        var message = ComponentDispatcher.CurrentKeyboardMessage;
        return message.message == 0 ? e.IsRepeat : (message.lParam.ToInt64() & WasDownBefore) != 0;
    }
}
