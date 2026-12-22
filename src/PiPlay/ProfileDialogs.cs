using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay;

/// <summary>An open Popout's window, as "Save as profile" may remember it.</summary>
internal sealed record PopoutSnapshot(bool Topmost, PlacementData? Placement);

/// <param name="Popout">The open Popout, or null when nothing is popped out.</param>
/// <param name="UpdatableProfile">The active profile when it does not hold this page.</param>
/// <param name="MayUseName">False keeps the dialog open: a name is taken and the user said no.</param>
internal sealed record SaveProfileRequest(
    string Url,
    string PageTitle,
    string SuggestedName,
    string? SuggestedColor,
    string AppAccent,
    PopoutSnapshot? Popout,
    string? UpdatableProfile,
    Func<Window, string, bool> MayUseName);

/// <param name="UpdateInstead">Change only the active profile's page; the rest is then ignored.</param>
internal sealed record SaveProfileChoice(
    bool UpdateInstead, string Name, string? Color, bool ColorPicked, bool RememberWindow);

/// <param name="DefaultPlace">The default window's last place.</param>
/// <param name="AccentPreview">Set only while editing the active profile, whose color paints the app.</param>
internal sealed record EditProfileRequest(
    Profile Profile,
    string AppAccent,
    bool DefaultFocused,
    bool DefaultTopmost,
    PlacementData? OpenPopoutPlace,
    PlacementData? DefaultPlace,
    Action<string>? AccentPreview,
    Func<Window, bool> ConfirmDelete);

/// <param name="Edited">The profile as it should be, or null to delete it.</param>
internal sealed record EditProfileChoice(Profile? Edited);

/// <summary>"Save as profile" and "Edit profile", on the shared dialog shell.</summary>
internal static class ProfileDialogs
{
    public static SaveProfileChoice? AskSave(Window? owner, SaveProfileRequest request)
    {
        var (window, choice) = BuildSave(owner, request);
        return window.ShowDialog() == true ? choice() : null;
    }

    internal static (Window Window, Func<SaveProfileChoice?> Choice) BuildSave(
        Window? owner, SaveProfileRequest request)
    {
        var win = Prompt.BuildShell(owner, "Save as profile", out var body, out var footer);
        var kind = ProfilePage.KindOf(request.Url);

        // What is being saved.
        var icon = new LineIcon
        {
            Data = AppIcons.ForKind(kind),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var tile = new Border { Width = 30, Height = 30, Child = icon, Margin = new Thickness(0, 0, 10, 0) };
        tile.SetResourceReference(Border.CornerRadiusProperty, "RadiusSwatch");
        void PaintTile(string? color)
        {
            var (fill, ink) = ProfilePanel.KindColors(color ?? request.AppAccent);
            tile.Background = fill;
            icon.Foreground = ink;
        }

        var page = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var pageTitle = Text(request.PageTitle, 13, "TextPrimary");
        pageTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        pageTitle.ToolTip = request.PageTitle;
        page.Children.Add(pageTitle);
        page.Children.Add(Text(
            request.Popout is null ? ProfilePage.Label(kind) : $"{ProfilePage.Label(kind)} · Playing in the Popout",
            11.5, "TextSecondary"));

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(tile);
        header.Children.Add(page);
        body.Children.Add(header);

        var nameBox = Field(body, "Name", request.SuggestedName, "Profile name");
        var nameError = Prompt.ValidationError();
        body.Children.Add(nameError);
        nameBox.TextChanged += (_, _) => nameError.Visibility = Visibility.Collapsed;

        body.Children.Add(Label("Color"));
        var swatches = new AccentSwatchRow { AllowsNone = true, SelectedColor = request.SuggestedColor };
        AutomationProperties.SetName(swatches, "Color");
        body.Children.Add(swatches);
        var colorPicked = false;
        swatches.ColorPicked += (_, _) =>
        {
            colorPicked = true;
            PaintTile(swatches.SelectedColor);
        };
        PaintTile(swatches.SelectedColor);

        CheckBox? remember = null;
        if (request.Popout is { } popout)
        {
            const string label = "Remember this Popout's window and pin";
            var values = PopoutValues(popout);
            var lines = new StackPanel();
            lines.Children.Add(Text(label, 13, "TextPrimary"));
            lines.Children.Add(Text(values, 11.5, "TextSecondary"));
            remember = new CheckBox { Content = lines, IsChecked = true, Margin = new Thickness(0, 14, 0, 0) };
            AutomationProperties.SetName(remember, label);
            AutomationProperties.SetHelpText(remember, values);
            body.Children.Add(remember);
        }

        SaveProfileChoice? result = null;
        var left = Footer(footer, out var save);
        if (request.UpdatableProfile is { } active)
        {
            var label = $"Update \u201C{active}\u201D instead";
            var update = new Button
            {
                Style = Find<Style>("DarkButton"),
                Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis },
                ToolTip = "Keep its name, color and Popout settings. Change only the page.",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 8, 0),
            };
            AutomationProperties.SetName(update, label);
            update.Click += (_, _) =>
            {
                result = new SaveProfileChoice(true, active, null, false, false);
                Accept(win);
            };
            left.Child = update;
        }

        save.Click += (_, _) =>
        {
            var name = nameBox.Text.Trim();
            if (name.Length == 0)
            {
                Show(nameError, "Enter a profile name.");
                nameBox.Focus();
                return;
            }
            if (!request.MayUseName(win, name)) return;
            result = new SaveProfileChoice(false, name, swatches.SelectedColor, colorPicked, remember?.IsChecked == true);
            Accept(win);
        };
        nameBox.Loaded += (_, _) => { nameBox.Focus(); nameBox.SelectAll(); };

        return (win, () => result);
    }

    public static EditProfileChoice? AskEdit(Window? owner, EditProfileRequest request)
    {
        var (window, choice) = BuildEdit(owner, request);
        return window.ShowDialog() == true ? choice() : null;
    }

    internal static (Window Window, Func<EditProfileChoice?> Choice) BuildEdit(
        Window? owner, EditProfileRequest request)
    {
        var profile = request.Profile;
        var win = Prompt.BuildShell(owner, "Edit profile", out var body, out var footer);

        var nameBox = Field(body, "Name", profile.Name, "Profile name");
        ((FrameworkElement)body.Children[0]).Margin = new Thickness(0, 0, 0, 6);   // nothing above the first
        var nameError = Prompt.ValidationError();
        body.Children.Add(nameError);
        nameBox.TextChanged += (_, _) => nameError.Visibility = Visibility.Collapsed;

        var urlBox = Field(body, "Address", profile.Url, "Profile address");
        urlBox.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
        urlBox.FontSize = 12.5;
        var urlError = Prompt.ValidationError();
        body.Children.Add(urlError);
        urlBox.TextChanged += (_, _) => urlError.Visibility = Visibility.Collapsed;

        var color = ProfileService.NormalizeAccentForStorage(profile.AccentColor);
        var custom = color is not null &&
            !ThemeCatalog.AccentOptions.Any(o => string.Equals(o.HexColor, color, StringComparison.OrdinalIgnoreCase));

        body.Children.Add(Label("Color"));
        var swatches = new AccentSwatchRow { AllowsNone = true, SelectedColor = color };
        AutomationProperties.SetName(swatches, "Color");
        var customButton = new ToggleButton
        {
            Style = Find<Style>("DisclosureButton"),
            Content = "Custom\u2026",
            IsChecked = custom,
        };
        // The row can hold a "Custom color" swatch, so the button says what it opens.
        AutomationProperties.SetName(customButton, "Custom color wheel");
        // Tab follows the order of the children, so they go in as they are drawn.
        var colorRow = Columns(swatches, customButton);
        body.Children.Add(colorRow);

        var wheel = new AccentColorPicker
        {
            ShowsSwatches = false,
            SelectedColor = color ?? request.AppAccent,
            Visibility = custom ? Visibility.Visible : Visibility.Collapsed,
            Margin = new Thickness(0, 12, 0, 0),
        };
        body.Children.Add(wheel);

        var divider = new Border { Height = 1, Margin = new Thickness(0, 16, 0, 14) };
        divider.SetResourceReference(Border.BackgroundProperty, "BorderSubtle");
        body.Children.Add(divider);
        var section = Text("When it pops out", 13, "TextPrimary");
        section.FontWeight = FontWeights.SemiBold;
        section.Margin = new Thickness(0, 0, 0, 8);
        body.Children.Add(section);

        var presentation = PopoutPresentationPolicy.NormalizeProfilePresentation(profile.Presentation);
        var view = Choices(body, "View",
            [$"Default ({(request.DefaultFocused ? "Focused" : "Standard")})", "Standard", "Focused"],
            presentation switch
            {
                PopoutPresentationPolicy.ProfilePresentationStandard => 1,
                PopoutPresentationPolicy.ProfilePresentationFocused => 2,
                _ => 0,
            });
        var pin = Choices(body, "Pin",
            [$"Default ({(request.DefaultTopmost ? "on" : "off")})", "On top", "Not on top"],
            profile.Topmost switch { true => 1, false => 2, null => 0 });

        // The place "Its own" means: the stored one, else the open Popout's, else the default window's.
        var openPlace = PlacementMath.ForNextLaunch(request.OpenPopoutPlace);
        var ownPlace = PlacementMath.ForNextLaunch(profile.Bounds)
            ?? openPlace ?? PlacementMath.ForNextLaunch(request.DefaultPlace);
        var window = Choices(body, "Window", ["Default", "Its own"], profile.Bounds is null ? 0 : 1);
        var itsOwn = window[1];
        itsOwn.IsEnabled = ownPlace is not null;

        var caption = Text(string.Empty, 11.5, "TextSecondary");
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.TextWrapping = TextWrapping.Wrap;
        void DescribeWindow()
        {
            caption.Text = ownPlace is null ? "Pop out a video first"
                : itsOwn.IsChecked == true ? $"{Size(ownPlace)}, where you last left it"
                : string.Empty;
        }
        foreach (var choice in window) choice.Checked += (_, _) => DescribeWindow();
        if (ownPlace is null)
        {
            itsOwn.ToolTip = "Pop out a video first";
            ToolTipService.SetShowOnDisabled(itsOwn, true);
        }

        var windowRow = new DockPanel { Margin = new Thickness(LabelColumn, 6, 0, 0) };
        if (openPlace is not null)
        {
            var use = new Button { Style = Find<Style>("DarkButton"), Content = "Use open Popout" };
            AutomationProperties.SetName(use, "Use open Popout");
            use.Click += (_, _) =>
            {
                ownPlace = openPlace;
                itsOwn.IsEnabled = true;
                itsOwn.IsChecked = true;
                DescribeWindow();
            };
            DockPanel.SetDock(use, Dock.Right);
            windowRow.Children.Add(use);
        }
        windowRow.Children.Add(caption);
        body.Children.Add(windowRow);
        DescribeWindow();

        EditProfileChoice? result = null;
        var left = Footer(footer, out var save);
        // Red on the neutral button, lifted until it reads there. The color sits on the label itself:
        // the app-wide TextBlock style would repaint one set on the button.
        var deleteLabel = new TextBlock
        {
            Text = "Delete\u2026",
            Foreground = new SolidColorBrush(
                ThemeColors.EnsureContrast(ColorOf("DangerPin"), ColorOf("SurfaceHover"), 4.5)),
        };
        var delete = new Button
        {
            Style = Find<Style>("DarkButton"),
            Content = deleteLabel,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(delete, "Delete profile");
        delete.Click += (_, _) =>
        {
            if (!request.ConfirmDelete(win)) return;
            result = new EditProfileChoice(null);
            Accept(win);
        };
        left.Child = delete;

        // A color the wheel cannot read yet has nothing to save.
        void UpdateSave() => save.IsEnabled =
            wheel.Visibility != Visibility.Visible || swatches.SelectedColor is null || wheel.IsSelectedReadable;
        swatches.ColorPicked += (_, _) =>
        {
            if (swatches.SelectedColor is { } picked) wheel.SelectedColor = picked;
            request.AccentPreview?.Invoke(swatches.SelectedColor ?? request.AppAccent);
            UpdateSave();
        };
        wheel.PreviewColorChanged += hex =>
        {
            swatches.SelectedColor = hex;
            request.AccentPreview?.Invoke(hex);
            UpdateSave();
        };
        wheel.ReadabilityChanged += _ => UpdateSave();
        customButton.Click += (_, _) =>
        {
            wheel.Visibility = customButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            UpdateSave();
        };

        save.Click += (_, _) =>
        {
            var name = nameBox.Text.Trim();
            if (name.Length == 0)
            {
                Show(nameError, "Enter a profile name.");
                nameBox.Focus();
                return;
            }

            // An address nobody touched is kept as it is, so an old profile can still be renamed.
            var url = profile.Url;
            if (!string.Equals(urlBox.Text, profile.Url, StringComparison.Ordinal))
            {
                if (!ProfilePage.IsSavable(urlBox.Text) ||
                    !YouTubeUrlHelper.IsSupportedProfileUrl(urlBox.Text, out url))
                {
                    Show(urlError, "Enter a supported YouTube URL.");
                    urlBox.Focus();
                    return;
                }
            }

            result = new EditProfileChoice(new Profile
            {
                Name = name,
                Url = url,
                Presentation = Selected(view) switch
                {
                    1 => PopoutPresentationPolicy.ProfilePresentationStandard,
                    2 => PopoutPresentationPolicy.ProfilePresentationFocused,
                    _ => null,
                },
                AccentColor = swatches.SelectedColor,
                Topmost = Selected(pin) switch { 1 => true, 2 => false, _ => null },
                Bounds = Selected(window) == 1 ? ownPlace : null,
            });
            Accept(win);
        };
        nameBox.Loaded += (_, _) => { nameBox.Focus(); nameBox.SelectAll(); };

        return (win, () => result);
    }

    // A dialog that was built but never shown, as the tests drive it, has no result to set.
    private static void Accept(Window dialog)
    {
        if (ComponentDispatcher.IsThreadModal) dialog.DialogResult = true;
    }

    /// <summary>"960 × 540 at 80, 80 · On top", in the units Windows scales.</summary>
    internal static string PopoutValues(PopoutSnapshot popout)
    {
        var pin = popout.Topmost ? "On top" : "Not on top";
        if (popout.Placement is not { } place) return pin;
        var scale = place.DpiScale > 0 && double.IsFinite(place.DpiScale) ? place.DpiScale : 1.0;
        var x = (int)Math.Round(place.X / scale);
        var y = (int)Math.Round(place.Y / scale);
        return $"{Size(place)} at {x}, {y} · {pin}";
    }

    private static string Size(PlacementData place)
    {
        var (width, height) = PlacementMath.ToDipSize(place);
        return $"{width} × {height}";
    }

    private const double LabelColumn = 70;

    private static T Find<T>(string key) => (T)Application.Current.FindResource(key);

    private static Color ColorOf(string key) => Find<SolidColorBrush>(key).Color;

    private static TextBlock Text(string text, double size, string brush)
    {
        var block = new TextBlock { Text = text, FontSize = size };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private static TextBlock Label(string text)
    {
        var label = Text(text, 12, "TextSecondary");
        label.Margin = new Thickness(0, 10, 0, 6);
        return label;
    }

    private static TextBox Field(Panel body, string label, string value, string automationName)
    {
        body.Children.Add(Label(label));
        var box = new TextBox { Text = value, Style = Find<Style>("DarkTextBox"), Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetName(box, automationName);
        body.Children.Add(box);
        return box;
    }

    private static void Show(TextBlock error, string message)
    {
        error.Text = message;
        error.Visibility = Visibility.Visible;
    }

    /// <summary>Save and Cancel at the right; the returned slot at the left takes one more button.</summary>
    private static Decorator Footer(Border footer, out Button save)
    {
        var cancel = new Button
        {
            Style = Find<Style>("DarkButton"), Content = "Cancel", MinWidth = 84, IsCancel = true,
        };
        save = new Button
        {
            Style = Find<Style>("AccentButton"), Content = "Save", MinWidth = 84, IsDefault = true,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(save);
        right.Children.Add(cancel);
        // The slot takes what Save and Cancel leave, so a long name in it cannot push them out.
        var left = new Decorator();
        footer.Child = Columns(left, right);
        return left;
    }

    /// <summary>The first takes the room the second does not need.</summary>
    private static Grid Columns(UIElement fill, UIElement fit)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(fit, 1);
        grid.Children.Add(fill);
        grid.Children.Add(fit);
        return grid;
    }

    /// <summary>One labelled row of exclusive choices, its columns sized to the labels.</summary>
    private static RadioButton[] Choices(Panel body, string label, string[] options, int selected)
    {
        var columns = new Grid();
        var buttons = new RadioButton[options.Length];
        for (var i = 0; i < options.Length; i++)
        {
            var button = new RadioButton
            {
                Style = Find<Style>("SegmentButton"),
                Content = options[i],
                IsChecked = i == selected,
            };
            AutomationProperties.SetName(button, $"{label}: {options[i]}");
            button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            columns.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(Math.Max(1, button.DesiredSize.Width), GridUnitType.Star),
            });
            Grid.SetColumn(button, i);
            columns.Children.Add(button);
            buttons[i] = button;
        }

        var group = new Border { Style = Find<Style>("SegmentGroup"), Child = columns };
        var caption = Text(label, 12, "TextSecondary");
        caption.Width = LabelColumn;
        caption.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        row.Children.Add(caption);
        row.Children.Add(group);
        body.Children.Add(row);
        return buttons;
    }

    private static int Selected(RadioButton[] choices) => Array.FindIndex(choices, c => c.IsChecked == true);
}
