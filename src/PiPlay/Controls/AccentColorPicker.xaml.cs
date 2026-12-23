using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PiPlay.Theme;

namespace PiPlay.Controls;

public partial class AccentColorPicker : UserControl
{
    private static readonly object DiscCacheGate = new();
    private static readonly Dictionary<DiscCacheKey, BitmapSource> DiscCache = [];

    /// <summary>Always a color: text that is not one yet, or never will be, leaves the last one in force.</summary>
    public static readonly DependencyProperty SelectedColorProperty =
        DependencyProperty.Register(nameof(SelectedColor), typeof(string), typeof(AccentColorPicker),
            new FrameworkPropertyMetadata(ThemeCatalog.DefaultAccentColor,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                (d, _) => ((AccentColorPicker)d).ShowSelectedColor(),
                (d, value) => ThemeCatalog.IsValidHex((string?)value)
                    ? ThemeCatalog.NormalizeAccentColor((string?)value)
                    : ((AccentColorPicker)d).SelectedColor));

    // The lightest surface an accent has to stand out on. It changes with the theme, and the note with it.
    private static readonly DependencyProperty LightestSurfaceProperty =
        DependencyProperty.Register("LightestSurface", typeof(Brush), typeof(AccentColorPicker),
            new PropertyMetadata(null, (d, _) =>
            {
                // What became of the typed text stays true in another theme.
                if (((AccentColorPicker)d)._announced is null or Painted) ((AccentColorPicker)d).ShowNote();
            }));

    public static readonly DependencyProperty ShowsSwatchesProperty =
        DependencyProperty.Register(nameof(ShowsSwatches), typeof(bool), typeof(AccentColorPicker),
            new PropertyMetadata(true, (d, e) => ((AccentColorPicker)d).PresetRow.Visibility =
                (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));

    private bool _updating;
    // The field whose text is no color, or none.
    private TextBox? _unfinished;
    // What the line is about: its words, or only that the color is painted lighter.
    private string? _announced;
    private const string Painted = "painted";
    // True only while the change originated from the disc/brightness (HSV) controls, so the
    // SelectedColor round-trip must NOT re-derive _h/_s/_v from the lossy 8-bit RGB (that collapses
    // hue toward red at low saturation/value).
    private bool _hsvOriginated;
    // The text box the user is actively editing, so its text is not rewritten out from under them.
    private TextBox? _editingTextBox;
    private double _h;
    private double _s = 1.0;
    private double _v = 1.0;

    public AccentColorPicker()
    {
        InitializeComponent();
        PresetRow.ColorPicked += (_, _) => SelectedColor = PresetRow.SelectedColor!;
        Loaded += (_, _) => RenderDisc();
        SizeChanged += (_, _) => RenderDisc();
        HueSatDisc.MouseLeftButtonDown += HueSatDisc_MouseLeftButtonDown;
        HueSatDisc.MouseLeftButtonUp += HueSatDisc_MouseLeftButtonUp;
        HueSatDisc.MouseMove += HueSatDisc_MouseMove;
        Unloaded += (_, _) => ReleaseHueSatCapture();

        SetResourceReference(LightestSurfaceProperty, "SurfaceHover");
        ShowSelectedColor();
    }

    public event Action<string>? PreviewColorChanged;

    public string SelectedColor
    {
        get => (string)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    /// <summary>False where the host shows its own swatch row and opens the wheel for a custom color.</summary>
    public bool ShowsSwatches
    {
        get => (bool)GetValue(ShowsSwatchesProperty);
        set => SetValue(ShowsSwatchesProperty, value);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        RenderDisc();
    }

    /// <summary>Brings every control in line with the color, except the field being typed in.</summary>
    private void ShowSelectedColor()
    {
        var color = ThemeColors.ParseColor(SelectedColor);
        // HSV-originated changes (disc/brightness) keep the authoritative _h/_s/_v; only genuine
        // RGB/hex/host edits re-derive HSV from the new color.
        if (!_hsvOriginated)
            (_h, _s, _v) = ColorMath.RgbToHsv(color);

        _updating = true;
        try
        {
            void Fill(TextBox field, string text)
            {
                if (ReferenceEquals(_editingTextBox, field)) return;
                field.Text = text;
                if (ReferenceEquals(_unfinished, field)) _unfinished = null;
            }

            Fill(HexInput, SelectedColor);
            Fill(RInput, color.R.ToString());
            Fill(GInput, color.G.ToString());
            Fill(BInput, color.B.ToString());
            PresetRow.SelectedColor = SelectedColor;
            ValueSlider.Value = _v;
            MoveThumb();
        }
        finally
        {
            _updating = false;
        }

        ShowNote();
        PreviewColorChanged?.Invoke(SelectedColor);
    }

    private void ValueSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating) return;
        _v = e.NewValue;
        SetSelectedFromHsv();
    }

    private void RgbInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        var field = (TextBox)sender;
        var (value, problem) = AccentInput.ReadChannel(field.Text, (string)field.Tag);
        var color = ThemeColors.ParseColor(SelectedColor);
        if (field == RInput) color.R = value ?? color.R;
        else if (field == GInput) color.G = value ?? color.G;
        else color.B = value ?? color.B;
        Typed(field, value is null ? null : AccentInput.Hex(color), problem);
    }

    private void HexInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        var (color, problem) = AccentInput.ReadHex(HexInput.Text);
        Typed(HexInput, color, problem);
    }

    /// <summary>A finished color takes effect at once. Anything else leaves the last one in force.</summary>
    private void Typed(TextBox field, string? color, string? problem)
    {
        _unfinished = color is null ? field : null;
        if (color is null)
        {
            ShowNote(problem: problem);
            return;
        }

        _editingTextBox = field;
        try
        {
            if (string.Equals(SelectedColor, color, StringComparison.Ordinal)) ShowSelectedColor();
            else SelectedColor = color;
        }
        finally
        {
            _editingTextBox = null;
        }
    }

    // Not when only the window loses the keyboard: a color copied from another app is still being typed.
    private void Field_LostFocus(object sender, RoutedEventArgs e) => Settle((TextBox)sender);

    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        // Enter is also the dialog's Done or Save. On unfinished text it only settles the field, so nobody
        // applies another color than the one they were typing without seeing it.
        if (e.Key != Key.Enter || !Settle((TextBox)sender)) return;
        ((TextBox)sender).SelectAll();
        e.Handled = true;
    }

    /// <summary>The field shows the color in force again. True when its text was no color.</summary>
    private bool Settle(TextBox field)
    {
        var unfinished = ReferenceEquals(_unfinished, field);
        _unfinished = null;
        _updating = true;
        try
        {
            var color = ThemeColors.ParseColor(SelectedColor);
            field.Text = field == HexInput ? SelectedColor
                : (field == RInput ? color.R : field == GInput ? color.G : color.B).ToString();
        }
        finally
        {
            _updating = false;
        }
        // It does not say which color stays: in Edit profile that can be none, whatever the wheel shows.
        if (unfinished) ShowNote(outcome: "Not a color, so nothing changed.");
        return unfinished;
    }

    /// <summary>
    /// The one line under the picker: what is wrong with the text, else what became of it, else that the
    /// color is painted lighter than it is stored.
    /// </summary>
    internal void ShowNote(string? problem = null, string? outcome = null)
    {
        var line = problem ?? outcome;
        var painted = line is null && GetValue(LightestSurfaceProperty) is SolidColorBrush surface
            ? AccentInput.PaintedInstead(SelectedColor, surface.Color)
            : null;
        NoteText.Text = line ?? (painted is null ? string.Empty
            : $"Too dark to stand out, so PiPlay paints it as {painted}.");
        NoteText.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "TextSecondary" : "DangerPin");
        NoteChip.Background = painted is null ? null : ThemeColors.Brush(painted);
        NoteChip.Visibility = painted is null ? Visibility.Collapsed : Visibility.Visible;

        // Said once. The painted color changes with every step of a slider, and a mistake stays the same
        // mistake while the user types on.
        var about = line ?? (painted is null ? null : Painted);
        if (about != _announced && about is not null && IsLoaded) Prompt.Announce(NoteText);
        _announced = about;
    }

    private void HueSatDisc_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        HueSatDisc.Focus();
        HueSatDisc.CaptureMouse();
        SetHueSaturationFromPoint(e.GetPosition(HueSatDisc));
        e.Handled = true;
    }

    private void HueSatDisc_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (HueSatDisc.IsMouseCaptured)
            SetHueSaturationFromPoint(e.GetPosition(HueSatDisc));
        ReleaseHueSatCapture();
        e.Handled = true;
    }

    private void HueSatDisc_MouseMove(object sender, MouseEventArgs e) =>
        MoveOnDisc(e.LeftButton, e.GetPosition(HueSatDisc));

    internal void MoveOnDisc(MouseButtonState left, Point point)
    {
        if (!HueSatDisc.IsMouseCaptured) return;
        if (left == MouseButtonState.Pressed) SetHueSaturationFromPoint(point);
        else ReleaseHueSatCapture();
    }

    private void ReleaseHueSatCapture()
    {
        if (HueSatDisc.IsMouseCaptured)
            HueSatDisc.ReleaseMouseCapture();
    }

    private void HueSatDisc_KeyDown(object sender, KeyEventArgs e)
    {
        var (x, y) = e.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0),
        };
        if ((x, y) == (0, 0) || (Keyboard.Modifiers & ~ModifierKeys.Control) != ModifierKeys.None) return;
        var step = Keyboard.Modifiers == ModifierKeys.Control ? 0.1 : 0.02;
        var angle = _h * Math.PI / 180.0;
        MoveMarkTo(Math.Cos(angle) * _s + x * step, Math.Sin(angle) * _s + y * step);
        e.Handled = true;   // or the dialog scrolls
    }

    private void SetHueSaturationFromPoint(Point point)
    {
        var size = Math.Min(HueSatDisc.ActualWidth, HueSatDisc.ActualHeight);
        if (size <= 0.0) return;
        var radius = size / 2.0;
        MoveMarkTo((point.X - radius) / radius, (point.Y - radius) / radius);
    }

    /// <summary>From the middle of the disc, in radii. A point outside lands on the rim.</summary>
    private void MoveMarkTo(double x, double y)
    {
        _s = Math.Clamp(Math.Sqrt(x * x + y * y), 0.0, 1.0);
        _h = ((Math.Atan2(y, x) * 180.0 / Math.PI) + 360.0) % 360.0;
        SetSelectedFromHsv();
        MoveThumb();   // black is black everywhere on the disc, so the color may not have changed
    }

    private void SetSelectedFromHsv()
    {
        _hsvOriginated = true;
        try
        {
            SelectedColor = AccentInput.Hex(ColorMath.HsvToRgb(_h, _s, _v));
        }
        finally
        {
            _hsvOriginated = false;
        }
    }

    private void RenderDisc()
    {
        var logicalSize = Math.Max(1, (int)Math.Round(Math.Min(
            HueSatDisc.ActualWidth > 0 ? HueSatDisc.ActualWidth : HueSatDisc.Width,
            HueSatDisc.ActualHeight > 0 ? HueSatDisc.ActualHeight : HueSatDisc.Height)));
        var dpi = VisualTreeHelper.GetDpi(this);
        var pixelWidth = Math.Max(1, (int)Math.Round(logicalSize * dpi.DpiScaleX));
        var pixelHeight = Math.Max(1, (int)Math.Round(logicalSize * dpi.DpiScaleY));
        HueSatDisc.Source = GetCachedDisc(
            pixelWidth,
            pixelHeight,
            96.0 * dpi.DpiScaleX,
            96.0 * dpi.DpiScaleY);
        MoveThumb();
    }

    internal static BitmapSource GetCachedDiscForTests(
        int pixelWidth,
        int pixelHeight,
        double dpiX = 96.0,
        double dpiY = 96.0) => GetCachedDisc(pixelWidth, pixelHeight, dpiX, dpiY);

    private static BitmapSource GetCachedDisc(int pixelWidth, int pixelHeight, double dpiX, double dpiY)
    {
        pixelWidth = Math.Max(1, pixelWidth);
        pixelHeight = Math.Max(1, pixelHeight);
        dpiX = NormalizeDpi(dpiX);
        dpiY = NormalizeDpi(dpiY);
        var key = new DiscCacheKey(pixelWidth, pixelHeight, dpiX, dpiY);

        lock (DiscCacheGate)
        {
            if (DiscCache.TryGetValue(key, out var cached))
                return cached;

            var bitmap = CreateDisc(pixelWidth, pixelHeight, dpiX, dpiY);
            DiscCache.Add(key, bitmap);
            return bitmap;
        }
    }

    private static BitmapSource CreateDisc(int pixelWidth, int pixelHeight, double dpiX, double dpiY)
    {
        var bitmap = new WriteableBitmap(
            pixelWidth, pixelHeight, dpiX, dpiY, PixelFormats.Pbgra32, null);
        var pixels = new int[pixelWidth * pixelHeight];
        var centerX = (pixelWidth - 1) / 2.0;
        var centerY = (pixelHeight - 1) / 2.0;
        var radiusX = Math.Max(centerX, 0.5);
        var radiusY = Math.Max(centerY, 0.5);
        var radiusPx = Math.Min(radiusX, radiusY);

        for (var y = 0; y < pixelHeight; y++)
        {
            for (var x = 0; x < pixelWidth; x++)
            {
                // Work in normalized logical coordinates so asymmetric X/Y DPI still renders a
                // circular disc when WPF maps the cached bitmap back into device-independent units.
                var dx = (x - centerX) / radiusX;
                var dy = (y - centerY) / radiusY;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                var alpha = Math.Clamp((1.0 - distance) * radiusPx + 0.5, 0.0, 1.0);
                if (alpha <= 0.0)
                {
                    pixels[y * pixelWidth + x] = 0x00000000;
                    continue;
                }

                var hue = ((Math.Atan2(dy, dx) * 180.0 / Math.PI) + 360.0) % 360.0;
                var saturation = Math.Clamp(distance, 0.0, 1.0);
                var color = ColorMath.HsvToRgb(hue, saturation, 1.0);
                var a = (uint)Math.Round(alpha * 255.0);
                var r = (uint)Math.Round(color.R * alpha);
                var g = (uint)Math.Round(color.G * alpha);
                var b = (uint)Math.Round(color.B * alpha);
                pixels[y * pixelWidth + x] = unchecked(
                    (int)((a << 24) | (r << 16) | (g << 8) | b));
            }
        }

        bitmap.WritePixels(
            new Int32Rect(0, 0, pixelWidth, pixelHeight), pixels, pixelWidth * 4, 0);
        bitmap.Freeze();
        return bitmap;
    }

    private static double NormalizeDpi(double dpi) =>
        double.IsFinite(dpi) && dpi > 0.0 ? Math.Round(dpi, 4) : 96.0;

    private void MoveThumb()
    {
        HueSatDisc.Reading = $"Hue {_h:0} degrees, saturation {_s * 100:0} percent";
        var size = Math.Min(HueSatDisc.ActualWidth > 0 ? HueSatDisc.ActualWidth : HueSatDisc.Width,
            HueSatDisc.ActualHeight > 0 ? HueSatDisc.ActualHeight : HueSatDisc.Height);
        if (size <= 0.0 || double.IsNaN(size)) return;
        var radius = size / 2.0;
        var angle = _h * Math.PI / 180.0;
        var x = radius + Math.Cos(angle) * _s * radius - HueSatThumb.Width / 2.0;
        var y = radius + Math.Sin(angle) * _s * radius - HueSatThumb.Height / 2.0;
        Canvas.SetLeft(HueSatThumb, x);
        Canvas.SetTop(HueSatThumb, y);
    }

    private readonly record struct DiscCacheKey(int PixelWidth, int PixelHeight, double DpiX, double DpiY);
}
