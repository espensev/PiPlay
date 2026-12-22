using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace PiPlay.Controls;

/// <summary>A row of <see cref="TabChoice"/>. To assistive technology it is a tab strip.</summary>
public sealed class TabStrip : StackPanel
{
    internal IEnumerable<TabChoice> Tabs => Children.OfType<TabChoice>().Where(t => t.Visibility == Visibility.Visible);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TabStrip owner) : FrameworkElementAutomationPeer(owner), ISelectionProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;
        protected override string GetClassNameCore() => nameof(TabStrip);
        protected override bool IsControlElementCore() => true;
        public override object GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.Selection ? this : base.GetPattern(pattern);

        public bool CanSelectMultiple => false;
        public bool IsSelectionRequired => true;
        public IRawElementProviderSimple[] GetSelection() =>
            [.. ((TabStrip)Owner).Tabs.Where(t => t.IsChecked == true).Select(t => ProviderFromPeer(CreatePeerForElement(t)))];
    }
}

/// <summary>One tab. It behaves like a RadioButton, whose arrow keys and single choice it shares.</summary>
public sealed class TabChoice : RadioButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    // The interface is named again because the radio button's peer answers null for the container.
    private sealed class Peer(TabChoice owner) : RadioButtonAutomationPeer(owner), ISelectionItemProvider
    {
        private TabChoice Tab => (TabChoice)Owner;
        private TabStrip? Strip => Tab.Parent as TabStrip;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
        protected override string GetClassNameCore() => nameof(TabChoice);
        protected override int GetSizeOfSetCore() => Strip?.Tabs.Count() ?? base.GetSizeOfSetCore();
        protected override int GetPositionInSetCore() =>
            Strip is { } strip ? strip.Tabs.TakeWhile(t => t != Tab).Count() + 1 : base.GetPositionInSetCore();

        bool ISelectionItemProvider.IsSelected => Tab.IsChecked == true;
        IRawElementProviderSimple? ISelectionItemProvider.SelectionContainer =>
            Strip is { } strip ? ProviderFromPeer(CreatePeerForElement(strip)) : null;

        void ISelectionItemProvider.Select()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            Tab.IsChecked = true;
        }

        void ISelectionItemProvider.AddToSelection()
        {
            if (Tab.IsChecked != true) throw new InvalidOperationException("Only one tab can be selected.");
        }

        void ISelectionItemProvider.RemoveFromSelection()
        {
            if (Tab.IsChecked == true) throw new InvalidOperationException("One tab is always selected.");
        }
    }
}
