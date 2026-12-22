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
    /// draggable title bar with a close button, and a content body the caller fills. Internal so a
    /// WPF test can assert the dark/borderless invariants without showing a modal.
    /// </summary>
    internal static Window BuildShell(Window? owner, string title, out StackPanel body)
        => BuildShellCore(owner, title, out body, footerOut: null);

    internal static Window BuildShell(Window? owner, string title, out StackPanel body, out Border footer)
    {
        Border? capturedFooter = null;
        var win = BuildShellCore(owner, title, out body, f => capturedFooter = f);
        footer = capturedFooter!;
        return win;
    }

    private static Window BuildShellCore(
        Window? owner,
        string title,
        out StackPanel body,
        Action<Border>? footerOut)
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

        var root = new DockPanel();

        var bar = new Grid { Height = 42 };
        bar.SetResourceReference(Panel.BackgroundProperty, "SurfaceBase");
        bar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) win.DragMove(); };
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
        close.Click += (_, _) => { win.DialogResult = false; };
        bar.Children.Add(close);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        if (footerOut is not null)
        {
            var footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(20, 12, 20, 12),
            };
            footer.SetResourceReference(Border.BackgroundProperty, "SurfaceBase");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            footerOut(footer);
        }

        body = new StackPanel { Margin = new Thickness(20) };
        if (footerOut is not null)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Content = body,
            };
            root.Children.Add(scroll);
        }
        else
        {
            root.Children.Add(body);
        }

        win.Content = new Border
        {
            // Borderless: no inner frame — the DWM frame is suppressed and the dialog reads as a
            // clean surface (the SurfaceBase title bar + AppBackground body already separate it).
            BorderThickness = new Thickness(0),
            Child = root,
        };
        return win;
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
    /// Themed dark Yes/No confirmation. Returns true only if the user confirms. Default focus is
    /// Cancel so Enter never confirms a destructive action by accident; <paramref name="danger"/>
    /// styles the confirm button as destructive (red). The title-bar close acts as Cancel.
    /// </summary>
    public static bool AskConfirm(Window owner, string title, string message, string confirmText, bool danger = false)
    {
        var win = BuildShell(owner, title, out var body);
        body.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16),
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var confirm = new Button { Content = confirmText, Style = Style(danger ? "DangerButton" : "AccentButton"), MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = Style("DarkButton"), MinWidth = 90, IsCancel = true, IsDefault = true };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        body.Children.Add(buttons);

        var result = false;
        confirm.Click += (_, _) => { result = true; win.DialogResult = true; };

        win.ShowDialog();
        return result;
    }

    /// <summary>Themed dark message dialog with a single OK button (done / not-ready / failed notices).</summary>
    public static void ShowInfo(Window owner, string title, string message)
    {
        var win = BuildShell(owner, title, out var body);
        body.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16),
        });

        var ok = new Button { Content = "OK", Style = Style("AccentButton"), MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => { win.DialogResult = true; };
        body.Children.Add(ok);

        win.ShowDialog();
    }
}
