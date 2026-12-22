using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Controls;

/// <summary>
/// The saved profiles as a list with one highlight. Moving the highlight never opens anything:
/// Enter or a click does, F2 or the pencil edits, and Escape leaves. The window that hosts the panel
/// carries those out.
/// </summary>
public partial class ProfilePanel : UserControl
{
    /// <summary>One line of the list; <see cref="Profile"/> is null on the "No profile" line.</summary>
    internal sealed class Row
    {
        public required Profile? Profile { get; init; }
        public required string Name { get; init; }
        public required string Detail { get; init; }
        public required bool IsActive { get; init; }
        public required Geometry Icon { get; init; }
        public required Brush IconBrush { get; init; }
        public required Brush Tile { get; init; }
        public required Brush CheckBrush { get; init; }
        public FontWeight Weight => IsActive ? FontWeights.SemiBold : FontWeights.Normal;
        public string AutomationName => $"{Name}, {Detail}";
        public string Status => IsActive ? "Active" : string.Empty;
        public string EditName => $"Edit {Name}";
        public override string ToString() => Name;
    }

    // Where the pointer was first seen since the list was loaded, then where it last moved to.
    private Point? _pointer;
    private bool _followingPointer;
    private bool _pressing;
    private ListBoxItem? _held;

    public ProfilePanel()
    {
        InitializeComponent();
    }

    /// <summary>Null opens no profile.</summary>
    internal event Action<Profile?>? OpenRequested;
    internal event Action<Profile>? EditRequested;
    internal event Action? SaveRequested;
    internal event Action? DismissRequested;

    /// <summary>The list may grow to this before it scrolls.</summary>
    internal double MaxListHeight
    {
        set => List.MaxHeight = value;
    }

    /// <summary>Show the profiles as they are now, highlighting the active one.</summary>
    /// <param name="saveRefusal">Why the open page cannot be saved, or null when it can.</param>
    internal void Load(IReadOnlyList<Profile> profiles, Profile? active, string? saveRefusal)
    {
        _pointer = null;
        var empty = profiles.Count == 0;
        List.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SavePageButton.IsEnabled = saveRefusal is null;
        SavePageButton.ToolTip = saveRefusal;
        // An empty panel whose button is off has the keyboard itself, so it says that and why.
        AutomationProperties.SetName(this, empty ? "No saved profiles" : "Profiles");
        AutomationProperties.SetHelpText(this, empty ? saveRefusal ?? string.Empty : string.Empty);

        var rows = profiles.Select(p => ProfileRow(p, ReferenceEquals(p, active))).ToList();
        rows.Add(NoProfileRow(active is null));
        List.ItemsSource = rows;
        List.SelectedItem = rows.Find(r => r.IsActive);
    }

    /// <summary>Put the keyboard on the highlighted row, or on the only thing an empty panel offers.</summary>
    internal void FocusHighlight()
    {
        if (List.Visibility != Visibility.Visible)
        {
            if (!SavePageButton.Focus()) Focus();
            return;
        }

        UpdateLayout();
        List.ScrollIntoView(List.SelectedItem);
        UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) is ListBoxItem row) row.Focus();
        else Focus();
    }

    private static Row ProfileRow(Profile profile, bool active)
    {
        var kind = ProfilePage.KindOf(profile.Url);
        var color = ProfileService.NormalizeAccentForStorage(profile.AccentColor);
        var (tile, icon) = KindColors(color);
        var plain = (Brush)Application.Current.FindResource("TextSecondary");
        return new Row
        {
            Profile = profile,
            Name = profile.Name,
            Detail = ProfilePage.Describe(profile),
            IsActive = active,
            Icon = AppIcons.ForKind(kind),
            IconBrush = icon,
            Tile = tile,
            // The active row can be highlighted too, and the highlight is the lighter fill.
            CheckBrush = color is null ? plain : ThemeColors.ContrastBrush(color, ThemeColor("SurfaceHover")),
        };
    }

    /// <summary>The tile behind a page-kind icon, and the icon on it, for a profile color or none.</summary>
    internal static (Brush Tile, Brush Icon) KindColors(string? color)
    {
        if (color is null)
            return (Frozen(ThemeColor("SurfaceRaised")), (Brush)Application.Current.FindResource("TextSecondary"));
        var tile = ThemeColors.Mix(ThemeColor("SurfaceBase"), ThemeColors.ParseColor(color), 0.17);
        return (Frozen(tile), ThemeColors.ContrastBrush(color, tile));
    }

    private static Row NoProfileRow(bool active)
    {
        var plain = (Brush)Application.Current.FindResource("TextSecondary");
        return new Row
        {
            Profile = null,
            Name = "No profile",
            Detail = "Your default color, view and window",
            IsActive = active,
            Icon = AppIcons.None,
            IconBrush = plain,
            Tile = Frozen(ThemeColor("SurfaceRaised")),
            CheckBrush = plain,
        };
    }

    private static Color ThemeColor(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private Row? Highlighted => List.SelectedItem as Row;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        // The Enter or Space that opened the panel may still be held; its repeats are not a choice.
        if (e.Key is Key.Enter or Key.Space && e.IsHeld())
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            DismissRequested?.Invoke();
            e.Handled = true;
            return;
        }

        if (List.Visibility != Visibility.Visible) return;   // the empty panel's button handles its own keys

        var last = List.Items.Count - 1;
        var at = List.SelectedIndex;
        switch (e.Key)
        {
            case Key.Up: MoveTo(at <= 0 ? last : at - 1); break;
            case Key.Down: MoveTo(at >= last ? 0 : at + 1); break;
            case Key.Home: MoveTo(0); break;
            case Key.End: MoveTo(last); break;
            case Key.Enter when Highlighted is { } row: OpenRequested?.Invoke(row.Profile); break;
            case Key.F2 when Highlighted?.Profile is { } profile: EditRequested?.Invoke(profile); break;
            default: return;
        }
        e.Handled = true;
    }

    private void MoveTo(int index)
    {
        List.SelectedIndex = index;
        FocusHighlight();
    }

    private void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        // WPF also reports a move when the rows slide under a pointer that is still, which would take
        // the highlight away from the arrow keys and the wheel.
        PointerAt(e.GetPosition(this), e.OriginalSource);
        if (_pressing) Hold(RowUnder(e.OriginalSource));
    }

    // A row opens on release, whichever one the pointer is on by then. That row looks pressed.
    private void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = RowUnder(e.OriginalSource);
        // The pencil on the row answers for itself.
        for (var at = e.OriginalSource as DependencyObject; at is Visual && at != row; at = VisualTreeHelper.GetParent(at))
            if (at is Button) return;
        _pressing = true;
        Hold(row);
    }

    private void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => LetGo();

    private void List_LostMouseCapture(object sender, MouseEventArgs e) => LetGo();

    private void LetGo()
    {
        _pressing = false;
        Hold(null);
    }

    private void Hold(ListBoxItem? row)
    {
        if (ReferenceEquals(row, _held)) return;
        if (_held is not null) PressLook.SetIsHeld(_held, false);
        _held = row;
        if (row is not null) PressLook.SetIsHeld(row, true);
    }

    internal void PointerAt(Point pointer, object source)
    {
        // The first report is where the pointer already lay as the list appeared under it.
        var moved = _pointer is { } last && pointer != last;
        _pointer = pointer;
        if (moved) HighlightUnder(source);
    }

    private void HighlightUnder(object source)
    {
        if (RowUnder(source) is not { } row || row.IsSelected) return;
        _followingPointer = true;
        row.IsSelected = true;
        // Screen readers follow keyboard focus; keep it with the highlight once it is in the list.
        if (List.IsKeyboardFocusWithin) row.Focus();
        _followingPointer = false;
    }

    // Focusing a row scrolls it into view. Under the pointer that would move the list away from it.
    private void Row_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e) =>
        e.Handled = _followingPointer;

    private void List_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (RowUnder(e.OriginalSource)?.Content is Row row) OpenRequested?.Invoke(row.Profile);
    }

    private ListBoxItem? RowUnder(object source) =>
        source is DependencyObject element
            ? ItemsControl.ContainerFromElement(List, element) as ListBoxItem
            : null;

    private void RowEdit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Row { Profile: { } profile }) EditRequested?.Invoke(profile);
    }

    private void SavePageButton_Click(object sender, RoutedEventArgs e) => SaveRequested?.Invoke();
}
