using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay;

/// <summary>
/// Themed, borderless dark dialogs (confirm, info, and the shell the profile dialogs use). Built in code so they
/// match the app's dark identity exactly — no light native title bar (mirrors SettingsWindow).
/// Self-contained, no extra deps.
/// </summary>
internal static class Prompt
{
    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    /// <summary>
    /// Build a borderless dark dialog shell (matches SettingsWindow): no inner border, a thin
    /// draggable title bar with a close button, and a content body and a footer the caller fills. Internal
    /// so a WPF test can assert the dark/borderless invariants without showing a modal.
    /// </summary>
    internal static Window BuildShell(Window? owner, string title, out StackPanel body, out Border footer)
    {
        var maxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 48);
        var win = new Window
        {
            Title = title,
            Owner = owner,
            // Also above a pinned Popout that lies over the owner: behind it, PiPlay would seem frozen.
            Topmost = owner?.Topmost == true ||
                      Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible && w.Topmost),
            Width = 480,
            MaxHeight = maxHeight,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = false,
            ShowInTaskbar = false,
            UseLayoutRounding = false,
            SnapsToDevicePixels = true,
        };
        win.SetResourceReference(Control.BackgroundProperty, "AppBackground");

        // Same native corner shape as the themed owner windows (docs/Theme_Preset_Differences.md): without this,
        // a round/square theme would leave the prompt as the only differently-shaped dialog. And the
        // same borderless treatment — suppress the Win11 DWM frame hairline so prompts match.
        win.SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            Services.WindowOpacityApplier.SetCornerMode(hwnd, Theme.ThemeResourceApplier.CurrentDwmCorners);
            Services.WindowOpacityApplier.SetBorderColor(hwnd, suppress: true);
        };

        win.PreviewKeyDown += (_, e) => IgnoreHeld(e);

        var root = new DockPanel();

        var bar = new Grid { Height = 42 };
        // A whole number of pixels high, or the line above the footer falls between two of them.
        var top = new SharpBorder { Child = bar };
        top.SetResourceReference(Border.BackgroundProperty, "SurfaceBase");
        top.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) win.DragMove(); };
        var titleText = new TextBlock
        {
            Text = title,
            Margin = new Thickness(16, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        bar.Children.Add(titleText);
        var close = new Button
        {
            Style = Style("CloseIconButton"),
            Content = "",
            ToolTip = "Close",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 5, 0),
        };
        // Icon-only and code-built, so UIA would otherwise expose the bare glyph (spec 20).
        AutomationProperties.SetName(close, "Close dialog");
        // Title-bar close behaves as Cancel: set DialogResult=false (which auto-closes the modal)
        // so ShowDialog() returns false, matching the IsCancel button. (Was win.Close() -> null.)
        close.Click += (_, _) => Answer(win, false);
        bar.Children.Add(close);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        body = new StackPanel { Margin = new Thickness(20) };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = body,
        };
        footer = new SharpBorder
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12, 20, 12),
        };
        footer.SetResourceReference(Border.BackgroundProperty, "SurfaceBase");
        footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");

        // Tab follows the order of the children, so the footer goes in after the body it belongs to.
        var rows = new Grid();
        rows.RowDefinitions.Add(new RowDefinition());
        rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(footer, 1);
        rows.Children.Add(scroll);
        rows.Children.Add(footer);
        root.Children.Add(rows);

        win.Content = new Border
        {
            // Borderless: no inner frame — the DWM frame is suppressed and the dialog reads as a
            // clean surface (the SurfaceBase title bar + AppBackground body already separate it).
            BorderThickness = new Thickness(0),
            Child = root,
        };
        return win;
    }

    /// <summary>
    /// The Enter that opened a dialog must not answer it, nor the Escape that left one leave the next, for
    /// being held a moment longer.
    /// </summary>
    internal static void IgnoreHeld(KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape && e.IsHeld()) e.Handled = true;
    }

    /// <summary>A dialog's buttons, side by side at the right end of its footer.</summary>
    internal static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in buttons)
        {
            button.MinWidth = 84;
            if (row.Children.Count > 0) button.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(button);
        }
        return row;
    }

    /// <summary>A validation line that lives directly under its field: announced
    /// politely when it appears or changes so screen readers read it.</summary>
    internal static TextBlock ValidationError()
    {
        var error = new TextBlock
        {
            Foreground = Brush("DangerPin"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 12),
        };
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        return error;
    }

    /// <summary>Show a live text and have a screen reader read it, which WPF does not do by itself.</summary>
    internal static void ShowLive(TextBlock line, string text)
    {
        line.Text = text;
        line.Visibility = Visibility.Visible;
        Announce(line);
    }

    internal static void Announce(TextBlock live) =>
        UIElementAutomationPeer.CreatePeerForElement(live)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    /// <summary>
    /// Themed dark Yes/No confirmation. Returns true only if the user confirms. The keyboard starts on
    /// Cancel so Enter never confirms a destructive action by accident; <paramref name="danger"/>
    /// styles the confirm button as destructive (red). The title-bar close acts as Cancel.
    /// </summary>
    public static bool AskConfirm(Window owner, string title, string message, string confirmText, bool danger = false)
    {
        var confirm = new Button { Content = confirmText, Style = Style(danger ? "DangerButton" : "AccentButton") };
        var cancel = new Button { Content = "Cancel", Style = Style("DarkButton"), IsCancel = true, IsDefault = true };
        var win = BuildMessage(owner, title, message, startOn: cancel, confirm, cancel);
        confirm.Click += (_, _) => Answer(win, true);
        return win.ShowDialog() == true;
    }

    // UI Automation can queue another answer before the first one closes the dialog.
    private static void Answer(Window dialog, bool answer)
    {
        if (dialog.IsVisible) dialog.DialogResult = answer;
    }

    /// <summary>Themed dark message dialog with a single OK button (done / not-ready / failed notices).</summary>
    public static void ShowInfo(Window owner, string title, string message)
    {
        var ok = new Button { Content = "OK", Style = Style("AccentButton"), IsDefault = true, IsCancel = true };
        BuildMessage(owner, title, message, startOn: ok, ok).ShowDialog();
    }

    private static Window BuildMessage(Window owner, string title, string message, Button startOn, params Button[] buttons)
    {
        var win = BuildShell(owner, title, out var body, out var footer);
        body.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
        });
        footer.Child = Buttons(buttons);
        startOn.Loaded += (_, _) => startOn.Focus();
        return win;
    }
}
