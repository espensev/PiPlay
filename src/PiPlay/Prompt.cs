using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay;

/// <summary>
/// Minimal themed, fully borderless-dark dialogs (text input, confirm, info). Built in code so they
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
            Topmost = owner?.Topmost ?? false,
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
        // same P1 borderless treatment — suppress the Win11 DWM frame hairline so prompts match.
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
        // Icon-only and code-built, so UIA would otherwise expose the bare glyph (REQ-UI-02).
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
            // P1 borderless: no inner frame — the DWM frame is suppressed and the dialog reads as a
            // clean surface (the SurfaceBase title bar + AppBackground body already separate it).
            BorderThickness = new Thickness(0),
            Child = root,
        };
        return win;
    }

    /// <summary>
    /// Build the profile playback-mode picker (spec 10, Phase 3 / spec 17 edit path): a dark combo
    /// offering "Use global default", "Normal page", and — only while the Compact player is enabled
    /// (<see cref="PlaybackModePolicy.CompactPlayerEnabled"/>) — "Compact player". Internal and returns
    /// a getter so a WPF test can round-trip the selection without showing the modal editor. The getter
    /// yields the durable <see cref="Models.Profile.Mode"/> token (null / "normal" / "compact"); an
    /// unknown incoming value is normalized to "use global". While Compact is dormant the dead option is
    /// hidden (so the picker never offers a mode the popout launcher would ignore) and a stored
    /// "compact"/"embed" profile falls back to "Use global default".
    /// </summary>
    internal static (FrameworkElement Element, Func<string?> SelectedMode) BuildModePicker(string? current)
    {
        var normalized = PlaybackModePolicy.NormalizeProfileMode(current);

        ComboBoxItem Item(string text, string? mode) => new() { Content = text, Tag = mode };
        var useGlobal = Item("Use global default", null);
        var normal = Item("Normal page", PlaybackModePolicy.ProfileModeNormal);

        var combo = new ComboBox { Style = Style("DarkComboBox"), Margin = new Thickness(0, 0, 0, 12) };
        combo.Items.Add(useGlobal);
        combo.Items.Add(normal);

        // Compact is dormant (PlaybackModePolicy.CompactPlayerEnabled): hide the dead option. Built via
        // a conditional expression rather than `if (const)` so the flag flips cleanly when it is ever
        // re-enabled, without an unreachable-code warning while it is false.
        ComboBoxItem? compact = PlaybackModePolicy.CompactPlayerEnabled
            ? Item("Compact player", PlaybackModePolicy.ProfileModeCompact)
            : null;
        if (compact is not null) combo.Items.Add(compact);

        combo.SelectedItem = normalized switch
        {
            PlaybackModePolicy.ProfileModeNormal => normal,
            PlaybackModePolicy.ProfileModeCompact when compact is not null => compact,
            _ => useGlobal,
        };

        return (combo, () => (combo.SelectedItem as ComboBoxItem)?.Tag as string);
    }

    /// <summary>
    /// Build the per-profile Popout presentation picker. It is deliberately separate from
    /// <see cref="BuildModePicker"/> because Focused is a watch-page presentation, not Compact
    /// playback. The getter returns the durable profile token (null / "standard" / "focused").
    /// </summary>
    internal static (FrameworkElement Element, Func<string?> SelectedPresentation)
        BuildPresentationPicker(string? current)
    {
        var normalized = PopoutPresentationPolicy.NormalizeProfilePresentation(current);

        ComboBoxItem Item(string text, string? presentation) => new() { Content = text, Tag = presentation };
        var useGlobal = Item("Use global default", null);
        var standard = Item("Standard", PopoutPresentationPolicy.ProfilePresentationStandard);
        var focused = Item("Focused overlay", PopoutPresentationPolicy.ProfilePresentationFocused);

        var combo = new ComboBox { Style = Style("DarkComboBox"), Margin = new Thickness(0, 0, 0, 12) };
        combo.Items.Add(useGlobal);
        combo.Items.Add(standard);
        combo.Items.Add(focused);
        combo.SelectedItem = normalized switch
        {
            PopoutPresentationPolicy.ProfilePresentationStandard => standard,
            PopoutPresentationPolicy.ProfilePresentationFocused => focused,
            _ => useGlobal,
        };

        return (combo, () => (combo.SelectedItem as ComboBoxItem)?.Tag as string);
    }

    internal static (FrameworkElement Element, Func<bool?> SelectedTopmost) BuildTopmostPicker(bool? current)
    {
        ComboBoxItem Item(string text, bool? value) => new() { Content = text, Tag = value };
        var useGlobal = Item("Use global default", null);
        var pinned = Item("Pin Popout on top", true);
        var unpinned = Item("Keep Popout unpinned", false);

        var combo = new ComboBox { Style = Style("DarkComboBox"), Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(combo, "Popout pin override");
        combo.Items.Add(useGlobal);
        combo.Items.Add(pinned);
        combo.Items.Add(unpinned);
        combo.SelectedItem = current switch
        {
            true => pinned,
            false => unpinned,
            null => useGlobal,
        };

        return (combo, () => (combo.SelectedItem as ComboBoxItem)?.Tag as bool?);
    }

    internal static string FormatBoundsSummary(PlacementData? bounds)
    {
        if (bounds is null) return "Follows global Popout position";
        var (w, h) = PlacementMath.ToDipSize(bounds);
        return $"Saved stage: {w} × {h} DIP";
    }

    internal static bool ValidateRequiredName(string? input, out string trimmed)
    {
        trimmed = (input ?? string.Empty).Trim();
        return trimmed.Length > 0;
    }

    /// <summary>Themed text-input dialog (used for naming a profile). Returns null if cancelled.</summary>
    public static string? AskText(
        Window owner,
        string title,
        string message,
        string initial = "",
        bool requireNonEmpty = false)
    {
        var win = BuildShell(owner, title, out var body);
        body.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = Brush("TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        });

        var box = new TextBox
        {
            Text = initial,
            Style = Style("DarkTextBox"),
            Margin = new Thickness(0, 0, 0, 10),
        };
        AutomationProperties.SetName(box, title);
        body.Children.Add(box);

        var error = new TextBlock
        {
            Foreground = Brush("DangerPin"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 12),
        };
        body.Children.Add(error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Save", Style = Style("AccentButton"), MinWidth = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = Style("DarkButton"), MinWidth = 90, IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        body.Children.Add(buttons);

        string? result = null;
        box.TextChanged += (_, _) =>
        {
            if (error.Visibility == Visibility.Visible) error.Visibility = Visibility.Collapsed;
        };
        ok.Click += (_, _) =>
        {
            if (requireNonEmpty && !ValidateRequiredName(box.Text, out var trimmed))
            {
                error.Text = "Enter a profile name.";
                error.Visibility = Visibility.Visible;
                box.Focus();
                return;
            }

            result = box.Text.Trim();
            win.DialogResult = true;
        };
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };

        return win.ShowDialog() == true ? result : null;
    }

    /// <summary>
    /// Themed Name + URL + Popout overrides profile editor (spec 17, Phase 2 edit path).
    /// Scrollable with a fixed footer so it fits comfortably at 125–150% DPI.
    /// </summary>
    public static (string Name, string Url, string? Mode, string? Presentation, string? AccentColor, bool? Topmost, PlacementData? Bounds)? EditProfile(
        Window owner, string name, string url, string? mode, string? accentColor = null,
        string? fallbackAccentColor = null, Action<string>? accentPreview = null,
        string? presentation = null, bool? topmost = null,
        PlacementData? currentBounds = null, PlacementData? capturableBounds = null)
    {
        var win = BuildShell(owner, "Edit profile", out var body, out var footer);

        body.Children.Add(new TextBlock
        {
            Text = "Name",
            Foreground = Brush("TextSecondary"),
            Margin = new Thickness(0, 0, 0, 4),
        });
        var nameBox = new TextBox { Text = name, Style = Style("DarkTextBox"), Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(nameBox, "Profile name");
        body.Children.Add(nameBox);

        body.Children.Add(new TextBlock
        {
            Text = "URL",
            Foreground = Brush("TextSecondary"),
            Margin = new Thickness(0, 0, 0, 4),
        });
        var urlBox = new TextBox { Text = url, Style = Style("DarkTextBox"), Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(urlBox, "Profile URL");
        body.Children.Add(urlBox);

        var (modePicker, selectedMode) = BuildModePicker(mode);
        var showModePicker = PlaybackModePolicy.CompactPlayerEnabled;
        if (showModePicker)
        {
            body.Children.Add(new TextBlock
            {
                Text = "Playback mode",
                Foreground = Brush("TextSecondary"),
                Margin = new Thickness(0, 0, 0, 4),
            });
            body.Children.Add(modePicker);
        }

        body.Children.Add(new TextBlock
        {
            Text = "Popout presentation",
            Foreground = Brush("TextSecondary"),
            Margin = new Thickness(0, 0, 0, 4),
        });
        var (presentationPicker, selectedPresentation) = BuildPresentationPicker(presentation);
        AutomationProperties.SetName(presentationPicker, "Popout presentation");
        body.Children.Add(presentationPicker);

        body.Children.Add(new TextBlock
        {
            Text = "Popout pin",
            Foreground = Brush("TextSecondary"),
            Margin = new Thickness(0, 0, 0, 4),
        });
        var (topmostPicker, selectedTopmost) = BuildTopmostPicker(topmost);
        body.Children.Add(topmostPicker);

        body.Children.Add(new TextBlock
        {
            Text = "Popout stage position & size",
            Foreground = Brush("TextSecondary"),
            Margin = new Thickness(0, 0, 0, 4),
        });
        var editedBounds = PlacementMath.ForNextLaunch(currentBounds);
        var boundsRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        boundsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        boundsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        boundsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var boundsSummary = new TextBlock
        {
            Text = FormatBoundsSummary(editedBounds),
            Foreground = Brush("TextPrimary"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        boundsRow.Children.Add(boundsSummary);
        if (capturableBounds is not null)
        {
            var captureBtn = new Button
            {
                Content = "Capture Popout",
                Style = Style("DarkButton"),
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "Save the open Popout window's current desktop position and size",
            };
            AutomationProperties.SetName(captureBtn, "Capture open Popout position and size");
            Grid.SetColumn(captureBtn, 1);
            captureBtn.Click += (_, _) =>
            {
                editedBounds = PlacementMath.ForNextLaunch(capturableBounds);
                boundsSummary.Text = FormatBoundsSummary(editedBounds);
            };
            boundsRow.Children.Add(captureBtn);
        }
        var clearBoundsBtn = new Button
        {
            Content = "Reset",
            Style = Style("DarkButton"),
            Margin = new Thickness(8, 0, 0, 0),
            ToolTip = "Clear saved position and size so this profile uses the global Popout layout",
        };
        AutomationProperties.SetName(clearBoundsBtn, "Reset saved Popout position and size");
        Grid.SetColumn(clearBoundsBtn, 2);
        clearBoundsBtn.Click += (_, _) =>
        {
            editedBounds = null;
            boundsSummary.Text = FormatBoundsSummary(null);
        };
        boundsRow.Children.Add(clearBoundsBtn);
        body.Children.Add(boundsRow);

        var useAccent = new CheckBox
        {
            Content = "Profile color",
            IsChecked = accentColor is not null,
            Foreground = Brush("TextPrimary"),
            Margin = new Thickness(0, 6, 0, 8),
            ToolTip = "Use a custom identity color for this profile",
        };
        body.Children.Add(useAccent);

        var accentPicker = new AccentColorPicker
        {
            SelectedColor = accentColor ?? fallbackAccentColor ?? ThemeCatalog.DefaultAccentColor,
            IsEnabled = useAccent.IsChecked == true,
            Margin = new Thickness(0, 0, 0, 12),
        };
        body.Children.Add(accentPicker);

        var error = new TextBlock
        {
            Foreground = Brush("DangerPin"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 4),
        };
        body.Children.Add(error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Save", Style = Style("AccentButton"), MinWidth = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = Style("DarkButton"), MinWidth = 90, IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        footer.Child = buttons;

        void UpdateAccentSaveState()
        {
            ok.IsEnabled = CanSaveProfileAccent(useAccent.IsChecked == true, accentPicker);
        }

        accentPicker.PreviewColorChanged += hex =>
        {
            if (useAccent.IsChecked == true)
                accentPreview?.Invoke(hex);
            UpdateAccentSaveState();
        };
        accentPicker.ReadabilityChanged += _ => UpdateAccentSaveState();
        useAccent.Checked += (_, _) =>
        {
            accentPicker.IsEnabled = true;
            if (accentPicker.IsSelectedReadable)
                accentPreview?.Invoke(accentPicker.SelectedColor);
            UpdateAccentSaveState();
        };
        useAccent.Unchecked += (_, _) =>
        {
            accentPicker.IsEnabled = false;
            accentPreview?.Invoke(fallbackAccentColor ?? ThemeCatalog.DefaultAccentColor);
            UpdateAccentSaveState();
        };
        UpdateAccentSaveState();

        (string Name, string Url, string? Mode, string? Presentation, string? AccentColor, bool? Topmost, PlacementData? Bounds)? result = null;
        ok.Click += (_, _) =>
        {
            var trimmedName = nameBox.Text.Trim();
            if (trimmedName.Length == 0)
            {
                error.Text = "Enter a name.";
                error.Visibility = Visibility.Visible;
                return;   // keep the dialog open
            }

            if (!YouTubeUrlHelper.IsSupportedProfileUrl(urlBox.Text, out var normalizedUrl))
            {
                error.Text = "Enter a supported YouTube URL.";
                error.Visibility = Visibility.Visible;
                return;   // keep the dialog open; nothing is saved
            }

            var editedAccent = useAccent.IsChecked == true ? accentPicker.SelectedColor : null;
            if (!CanSaveProfileAccent(useAccent.IsChecked == true, accentPicker))
            {
                error.Text = "Choose a valid profile color or turn the profile accent off.";
                error.Visibility = Visibility.Visible;
                return;
            }

            result = (trimmedName, normalizedUrl, selectedMode(), selectedPresentation(), editedAccent, selectedTopmost(), editedBounds);
            win.DialogResult = true;
        };
        nameBox.Loaded += (_, _) => { nameBox.Focus(); nameBox.SelectAll(); };

        return win.ShowDialog() == true ? result : null;
    }

    internal static bool CanSaveProfileAccent(bool useProfileAccent, AccentColorPicker accentPicker) =>
        !useProfileAccent || (accentPicker.IsSelectedReadable && ProfileService.ValidateAccent(accentPicker.SelectedColor));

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
