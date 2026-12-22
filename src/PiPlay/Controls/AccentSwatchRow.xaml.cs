using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Controls;

/// <summary>
/// The curated accent colors with the current one marked. A color from outside the catalog gets a
/// swatch of its own at the end, which stays so the color can be picked again after another.
/// </summary>
public partial class AccentSwatchRow : UserControl
{
    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(
        nameof(SelectedColor), typeof(string), typeof(AccentSwatchRow),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((AccentSwatchRow)d).ShowSelection(),
            (_, value) => ProfileService.NormalizeAccentForStorage((string?)value)));

    public static readonly DependencyProperty AllowsNoneProperty = DependencyProperty.Register(
        nameof(AllowsNone), typeof(bool), typeof(AccentSwatchRow),
        new PropertyMetadata(false, (d, _) => ((AccentSwatchRow)d).ShowSelection()));

    private readonly RadioButton _none;
    private readonly RadioButton _custom;
    private readonly List<RadioButton> _catalog = [];
    private bool _showing;

    public AccentSwatchRow()
    {
        InitializeComponent();
        _none = Swatch("No color", null);
        _none.ToolTip = "No color: use the app color";
        _none.SetResourceReference(BackgroundProperty, "SurfaceRaised");
        _none.Content = new LineIcon { Data = AppIcons.None, Size = 16 };
        foreach (var option in ThemeCatalog.AccentOptions) _catalog.Add(Swatch(option.DisplayName, option.HexColor));
        _custom = Swatch("Custom color", null);
        ShowSelection();
    }

    /// <summary>Raised when the user picks a swatch, never when code sets <see cref="SelectedColor"/>.</summary>
    public event EventHandler? ColorPicked;

    /// <summary>#RRGGBB, or null for no color.</summary>
    public string? SelectedColor
    {
        get => (string?)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    /// <summary>Offers "No color" first, for something that may inherit the app color.</summary>
    public bool AllowsNone
    {
        get => (bool)GetValue(AllowsNoneProperty);
        set => SetValue(AllowsNoneProperty, value);
    }

    internal IReadOnlyList<RadioButton> VisibleSwatchesForTests =>
        Row.Children.Cast<RadioButton>().Where(s => s.Visibility == Visibility.Visible).ToList();

    private RadioButton Swatch(string name, string? color)
    {
        var swatch = new RadioButton { Style = (Style)Resources["SwatchButton"], Tag = color, ToolTip = name };
        if (color is not null) swatch.Background = ThemeColors.Brush(color);
        AutomationProperties.SetName(swatch, name);
        swatch.Checked += Swatch_Checked;
        Row.Children.Add(swatch);
        return swatch;
    }

    private void Swatch_Checked(object sender, RoutedEventArgs e)
    {
        if (_showing) return;
        SelectedColor = (string?)((RadioButton)sender).Tag;
        ColorPicked?.Invoke(this, EventArgs.Empty);
    }

    private void ShowSelection()
    {
        if (_custom is null) return;   // a property set from XAML can arrive before the row is built
        _showing = true;
        try
        {
            var known = _catalog.Find(s => string.Equals((string?)s.Tag, SelectedColor, StringComparison.OrdinalIgnoreCase));
            var isCustom = SelectedColor is not null && known is null;
            _none.Visibility = AllowsNone ? Visibility.Visible : Visibility.Collapsed;
            if (isCustom)
            {
                _custom.Tag = SelectedColor;
                _custom.Background = ThemeColors.Brush(SelectedColor!);
            }
            _custom.Visibility = _custom.Tag is null ? Visibility.Collapsed : Visibility.Visible;
            foreach (RadioButton swatch in Row.Children)
                swatch.IsChecked = swatch == (known ?? (isCustom ? _custom : _none));
        }
        finally
        {
            _showing = false;
        }
    }
}
