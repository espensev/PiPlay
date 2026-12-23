using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace PiPlay.Controls;

/// <summary>
/// The hue and saturation disc as one control: it can hold the keyboard, and a screen reader hears where
/// the mark is. <see cref="AccentColorPicker"/> moves the mark.
/// </summary>
public sealed class HueDisc : Image
{
    private string _reading = string.Empty;

    public HueDisc()
    {
        Focusable = true;
        FocusVisualStyle = null;   // the picker draws a round one
    }

    /// <summary>Where the mark is, in words.</summary>
    internal string Reading
    {
        get => _reading;
        set
        {
            if (value == _reading) return;
            var before = _reading;
            _reading = value;
            UIElementAutomationPeer.FromElement(this)?
                .RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, before, value);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(HueDisc owner) : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetClassNameCore() => nameof(HueDisc);
        public override object GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.Value ? this : base.GetPattern(pattern);

        public string Value => ((HueDisc)Owner).Reading;
        public bool IsReadOnly => true;   // the fields beside it take a typed color
        public void SetValue(string value) => throw new InvalidOperationException("Use the color fields.");
    }
}
