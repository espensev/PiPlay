using System.Windows.Controls.Primitives;

namespace PiPlay.Controls;

/// <summary>
/// A toggle whose state is not its own to change. A press by mouse, key or UI Automation only asks; the
/// owner sets the state once it is true. An ordinary toggle would show and announce the new state first.
/// </summary>
public sealed class AskingToggle : ToggleButton
{
    public event EventHandler? Asked;

    protected override void OnToggle() => Asked?.Invoke(this, EventArgs.Empty);
}
