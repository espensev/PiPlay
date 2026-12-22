using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PiPlay.Theme;

namespace PiPlay.Controls;

/// <summary>
/// What a theme card shows: a small window over stripes, the theme's name and one line about it.
/// All three are read from <see cref="ThemeCatalog"/>, so a preset cannot change under its card.
/// </summary>
public sealed class ThemeCardContent : StackPanel
{
    public static readonly DependencyProperty ThemeIdProperty = DependencyProperty.Register(
        nameof(ThemeId), typeof(string), typeof(ThemeCardContent),
        new PropertyMetadata(null, (d, _) => ((ThemeCardContent)d).Build()));

    public string? ThemeId
    {
        get => (string?)GetValue(ThemeIdProperty);
        set => SetValue(ThemeIdProperty, value);
    }

    /// <summary>The name and the line, as a screen reader should hear the card.</summary>
    internal string Description { get; private set; } = "";

    /// <summary>How see-through the theme's windows are, and how round.</summary>
    internal static string Summary(ThemePreset preset)
    {
        var solid = preset.DefaultActiveWindowOpacity >= 1
            ? "Solid"
            : $"{Math.Round(preset.DefaultActiveWindowOpacity * 100)}% solid";
        var corners = preset.Radii.PopoutFrame switch
        {
            <= 4 => "tight",
            <= 16 => "soft",
            _ => "round",
        };
        return $"{solid}, {corners} corners";
    }

    private void Build()
    {
        var preset = ThemeCatalog.PresetFor(ThemeId);
        var line = Summary(preset);
        Description = $"{preset.DisplayName}, {line}";

        var summary = new TextBlock
        {
            Text = line,
            FontSize = 11.5,
            Margin = new Thickness(3, 1, 3, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        summary.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

        Children.Clear();
        Children.Add(new ThemePicture(preset));
        Children.Add(new TextBlock
        {
            Text = preset.DisplayName,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(3, 7, 3, 0),
        });
        Children.Add(summary);
    }
}

/// <summary>
/// A window in miniature: the preset's surfaces, corners and default accent, at its default opacity
/// over stripes, so the see-through level shows. Only the stripes follow the theme in use.
/// </summary>
internal sealed class ThemePicture : FrameworkElement
{
    internal const double PictureHeight = 74;

    private static readonly DependencyProperty LightStripeProperty = Register("LightStripe", typeof(Brush));
    private static readonly DependencyProperty DarkStripeProperty = Register("DarkStripe", typeof(Brush));
    private static readonly DependencyProperty FrameRadiusProperty = Register("FrameRadius", typeof(CornerRadius));

    private readonly ThemePreset _preset;

    public ThemePicture(ThemePreset preset)
    {
        _preset = preset;
        Height = PictureHeight;
        SetResourceReference(LightStripeProperty, "TextSecondary");
        SetResourceReference(DarkStripeProperty, "BorderStrong");
        SetResourceReference(FrameRadiusProperty, "RadiusPanel");
    }

    private static DependencyProperty Register(string name, Type type) => DependencyProperty.Register(
        name, type, typeof(ThemePicture),
        new FrameworkPropertyMetadata(type == typeof(CornerRadius) ? default(CornerRadius) : null,
            FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var frame = ((CornerRadius)GetValue(FrameRadiusProperty)).TopLeft;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, PictureHeight), frame, frame));
        dc.DrawRectangle(Stripes(), null, new Rect(0, 0, width, PictureHeight));

        var window = new Rect(10, 8, Math.Max(0, width - 20), PictureHeight - 16);
        // The preset's radii, scaled down with the window they belong to.
        var outer = _preset.Radii.PopoutFrame * 0.55;
        var inner = _preset.Radii.Button * 0.5;
        var palette = _preset.Palette;
        var block = new SolidColorBrush(ThemeColors.Mix(
            ThemeColors.ParseColor(palette.SurfaceRaised), ThemeColors.ParseColor(palette.SurfaceHover), 0.35));

        dc.PushOpacity(_preset.DefaultActiveWindowOpacity);
        dc.PushClip(new RectangleGeometry(window, outer, outer));
        dc.DrawRectangle(Solid(palette.AppBackground), null, window);
        dc.DrawRectangle(Solid(palette.SurfaceBase), null, new Rect(window.X, window.Y, window.Width, 18));
        dc.DrawRoundedRectangle(block, null, new Rect(window.X + 6, window.Y + 4, 44, 10), inner, inner);
        dc.DrawRoundedRectangle(Solid(_preset.DefaultAccentColor), null,
            new Rect(window.Right - 40, window.Y + 4, 34, 10), inner, inner);
        dc.DrawRoundedRectangle(block, null,
            new Rect(window.X + 6, window.Bottom - 32, Math.Max(0, window.Width - 12), 26), inner, inner);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private LinearGradientBrush Stripes()
    {
        var light = (GetValue(LightStripeProperty) as SolidColorBrush)?.Color ?? Colors.Gray;
        var dark = (GetValue(DarkStripeProperty) as SolidColorBrush)?.Color ?? Colors.Black;
        // Two 7 DIP bands at 45 degrees: 14 DIP across the bands is 9.9 along each axis.
        return new LinearGradientBrush(
            new GradientStopCollection { new(light, 0), new(light, 0.5), new(dark, 0.5), new(dark, 1) },
            new Point(0, 0), new Point(9.9, 9.9))
        {
            MappingMode = BrushMappingMode.Absolute,
            SpreadMethod = GradientSpreadMethod.Repeat,
        };
    }

    private static SolidColorBrush Solid(string hex) => new(ThemeColors.ParseColor(hex));
}
