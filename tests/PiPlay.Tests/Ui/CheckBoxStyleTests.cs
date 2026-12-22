using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Wpf)]
public class CheckBoxStyleTests
{
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_tick_stays_inside_its_box_in_every_theme(string themeId) => StaTestThread.Invoke(() =>
    {
        var settings = new AppSettings();
        settings.Theme.ThemeId = themeId;
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        try
        {
            var check = new CheckBox { Content = "x", IsChecked = true };
            using var source = UiInput.Hidden(check);
            var box = (Border)check.Template.FindName("bd", check);
            var tick = (Path)check.Template.FindName("CheckMark", check);

            var ink = tick.Data.GetRenderBounds(new Pen(Brushes.Black, tick.StrokeThickness));
            ink = tick.TransformToAncestor(box).TransformBounds(ink);
            var centre = new Point(box.ActualWidth / 2, box.ActualHeight / 2);

            Assert.Equal(centre.X, ink.X + ink.Width / 2, 1.0);
            Assert.Equal(centre.Y, ink.Y + ink.Height / 2, 1.0);
            // A rounded box is a circle at its most: every vertex of the stroke has to fit in one.
            var inner = box.ActualWidth / 2 - box.BorderThickness.Left;
            var figure = tick.Data.GetFlattenedPathGeometry().Figures.Single();
            var points = figure.Segments.SelectMany(s => s is PolyLineSegment many
                    ? many.Points : (IEnumerable<Point>)[((LineSegment)s).Point])
                .Prepend(figure.StartPoint);
            foreach (var point in points)
            {
                var at = tick.TransformToAncestor(box).Transform(point);
                Assert.True((at - centre).Length + tick.StrokeThickness / 2 <= inner,
                    $"{themeId}: the tick reaches {(at - centre).Length + 1:0.0} of {inner:0.0}");
            }
        }
        finally
        {
            ThemeResourceApplier.Apply(Application.Current.Resources, new AppSettings().Theme);
        }
    });
}
