using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ProfilePanelTests
{
    private const string Video = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";

    private static List<Profile> Sample() =>
    [
        new() { Name = "Lo-fi mixes", Url = Video + "&list=RDdQw4w9WgXcQ", AccentColor = "#E24A5B" },
        new() { Name = "Deep house 24/7", Url = Video },
        new() { Name = "Blender Studio", Url = "https://www.youtube.com/@blender", AccentColor = "#9E84F0" },
    ];

    private sealed class Panel : IDisposable
    {
        public readonly ProfilePanel Control = new();
        public readonly List<string> Asked = [];
        private readonly HwndSource _source;

        public Panel(IReadOnlyList<Profile> profiles, Profile? active, string? saveRefusal = null)
        {
            Control.OpenRequested += p => Asked.Add("open " + (p?.Name ?? "nothing"));
            Control.EditRequested += p => Asked.Add("edit " + p.Name);
            Control.SaveRequested += () => Asked.Add("save");
            Control.DismissRequested += () => Asked.Add("dismiss");
            Control.Load(profiles, active, saveRefusal);
            _source = UiInput.Hidden(Control);
        }

        public ListBox List => (ListBox)Control.FindName("List");

        public string Highlighted => List.SelectedItem!.ToString()!;

        public List<ListBoxItem> Rows => UiInput.Descendants<ListBoxItem>(List).ToList();

        public T Part<T>(int row, string name) where T : FrameworkElement =>
            UiInput.Descendants<T>(Rows[row]).Single(e => e.Name == name);

        public void Press(Key key) => UiInput.Press(Rows.FirstOrDefault(r => r.IsSelected) ?? (UIElement)Control, key, _source);

        public void Dispose() => _source.Dispose();
    }

    [Fact]
    public void Rows_say_what_each_profile_opens_and_which_one_is_active() => StaTestThread.Invoke(() =>
    {
        var profiles = Sample();
        using var panel = new Panel(profiles, profiles[1]);

        Assert.Equal(
            [
                "Lo-fi mixes, Mix",
                "Deep house 24/7, Video",
                "Blender Studio, Channel · Opens in this window",
                "No profile, Your default color, view and window",
            ],
            panel.Rows.Select(AutomationProperties.GetName));
        Assert.Equal(["", "Active", "", ""], panel.Rows.Select(AutomationProperties.GetItemStatus));
        Assert.Equal("Deep house 24/7", panel.Highlighted);
        Assert.Equal([false, true, false, false],
            Enumerable.Range(0, 4).Select(i => panel.Part<LineIcon>(i, "RowCheck").Visibility == Visibility.Visible));
        Assert.Equal(FontWeights.SemiBold, panel.Part<TextBlock>(1, "RowName").FontWeight);
        Assert.Equal(FontWeights.Normal, panel.Part<TextBlock>(0, "RowName").FontWeight);
        Assert.Equal("Deep house 24/7", panel.Rows[1].ToolTip);
        Assert.Equal(AppIcons.Channel, UiInput.Descendants<LineIcon>(panel.Rows[2]).First().Data);
    });

    [Fact]
    public void The_highlight_moves_and_wraps_without_opening_anything() => StaTestThread.Invoke(() =>
    {
        var profiles = Sample();
        using var panel = new Panel(profiles, profiles[0]);

        panel.Press(Key.Up);
        Assert.Equal("No profile", panel.Highlighted);
        panel.Press(Key.Down);
        Assert.Equal("Lo-fi mixes", panel.Highlighted);
        panel.Press(Key.Down);
        Assert.Equal("Deep house 24/7", panel.Highlighted);
        panel.Press(Key.End);
        Assert.Equal("No profile", panel.Highlighted);
        panel.Press(Key.Home);
        Assert.Equal("Lo-fi mixes", panel.Highlighted);
        UiInput.Type(panel.List, "b");
        Assert.Equal("Blender Studio", panel.Highlighted);
        panel.Control.PointerAt(new Point(10, 10), panel.Part<TextBlock>(0, "RowName"));   // where it lay
        panel.Control.PointerAt(new Point(10, 60), panel.Part<TextBlock>(1, "RowName"));
        Assert.Equal("Deep house 24/7", panel.Highlighted);

        // Only the highlighted row offers the pencil.
        Assert.Equal([Visibility.Hidden, Visibility.Visible, Visibility.Hidden, Visibility.Hidden],
            Enumerable.Range(0, 4).Select(i => panel.Part<Button>(i, "RowEdit").Visibility));

        var peer = UIElementAutomationPeer.CreatePeerForElement(panel.List);
        var first = peer.GetChildren().First();
        ((ISelectionItemProvider)first.GetPattern(PatternInterface.SelectionItem)).Select();
        Assert.Equal("Lo-fi mixes", panel.Highlighted);

        Assert.Empty(panel.Asked);
    });

    [Fact]
    public void Enter_and_a_click_open_and_F2_and_the_pencil_edit() => StaTestThread.Invoke(() =>
    {
        var profiles = Sample();
        using var panel = new Panel(profiles, profiles[0]);

        panel.Press(Key.Enter);                                       // the active one opens again
        UiInput.Release(panel.Part<TextBlock>(1, "RowName"));
        panel.Press(Key.F2);                                          // the highlight is still on the first
        var pencil = panel.Part<Button>(0, "RowEdit");
        Assert.Equal("Edit (F2)", pencil.ToolTip);
        Assert.Equal("Edit Lo-fi mixes", AutomationProperties.GetName(pencil));
        UiInput.Release(pencil);                                      // the release belongs to the pencil
        UiInput.Click(pencil);
        panel.Press(Key.Escape);
        panel.Press(Key.End);
        panel.Press(Key.F2);                                          // "No profile" has nothing to edit
        panel.Press(Key.Enter);

        Assert.Equal(
            [
                "open Lo-fi mixes", "open Deep house 24/7", "edit Lo-fi mixes", "edit Lo-fi mixes",
                "dismiss", "open nothing",
            ],
            panel.Asked);
    });

    [Fact]
    public void A_pointer_that_has_not_moved_takes_no_highlight() => StaTestThread.Invoke(() =>
    {
        var profiles = Sample();
        using var panel = new Panel(profiles, profiles[0]);
        var resting = new Point(40, 120);

        // The list appears under it, then scrolls under it.
        panel.Control.PointerAt(resting, panel.Part<TextBlock>(2, "RowName"));
        panel.Control.PointerAt(resting, panel.Part<TextBlock>(1, "RowName"));
        Assert.Equal("Lo-fi mixes", panel.Highlighted);

        panel.Control.PointerAt(new Point(40, 121), panel.Part<TextBlock>(1, "RowName"));
        Assert.Equal("Deep house 24/7", panel.Highlighted);
    });

    [Fact]
    public void A_reopened_panel_forgets_where_the_pointer_was() => StaTestThread.Invoke(() =>
    {
        var profiles = Sample();
        using var panel = new Panel(profiles, profiles[0]);
        panel.Control.PointerAt(new Point(40, 20), panel.Part<TextBlock>(0, "RowName"));
        panel.Control.PointerAt(new Point(40, 70), panel.Part<TextBlock>(1, "RowName"));
        Assert.Equal("Deep house 24/7", panel.Highlighted);

        // The pointer went on while the panel was closed, and the list appears under it there.
        panel.Control.Load(profiles, profiles[0], null);
        panel.Control.UpdateLayout();
        panel.Control.PointerAt(new Point(40, 120), panel.Part<TextBlock>(2, "RowName"));
        Assert.Equal("Lo-fi mixes", panel.Highlighted);

        panel.Control.PointerAt(new Point(40, 121), panel.Part<TextBlock>(2, "RowName"));
        Assert.Equal("Blender Studio", panel.Highlighted);
    });

    [Fact]
    public void The_scrolling_list_does_not_hand_the_highlight_to_a_still_pointer() => StaTestThread.Invoke(() =>
    {
        var profiles = Sample();
        using var panel = new Panel(profiles, profiles[0]);

        // Two reports from a pointer nobody touched, with another row under it the second time.
        foreach (var row in new[] { 1, 2 })
        {
            panel.Part<TextBlock>(row, "RowName").RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
            {
                RoutedEvent = Mouse.PreviewMouseMoveEvent,
            });
        }

        Assert.Equal("Lo-fi mixes", panel.Highlighted);
    });

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public void A_key_still_held_from_the_button_opens_nothing(Key key) => StaTestThread.Invoke(() =>
    {
        var profiles = Sample();
        using var panel = new Panel(profiles, profiles[0]);
        using var empty = new Panel([], null);
        using var source = UiInput.Hidden();

        Assert.True(UiInput.Press(panel.Rows[0], key, source, repeat: true));
        Assert.True(UiInput.Press((Button)empty.Control.FindName("SavePageButton"), key, source, repeat: true));

        Assert.Empty(panel.Asked);
        Assert.Empty(empty.Asked);
    });

    [Theory]
    [InlineData(null)]
    [InlineData("Open a video, playlist or channel to save it")]
    public void An_empty_panel_offers_to_save_the_page(string? refusal) => StaTestThread.Invoke(() =>
    {
        using var panel = new Panel([], null, refusal);
        var save = (Button)panel.Control.FindName("SavePageButton");

        Assert.Equal(Visibility.Collapsed, panel.List.Visibility);
        Assert.Equal(refusal is null, save.IsEnabled);
        Assert.Equal(refusal, save.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(save));
        Assert.Contains(UiInput.Descendants<TextBlock>(panel.Control), t => t.Text == "Save what you come back to");
        UiInput.Click(save);
        panel.Press(Key.Escape);
        Assert.Equal(["save", "dismiss"], panel.Asked);
    });

    [Fact]
    public void Many_profiles_scroll_inside_the_room_given_and_long_names_are_trimmed() => StaTestThread.Invoke(() =>
    {
        var profiles = Enumerable.Range(0, 30)
            .Select(i => new Profile { Name = $"A very long profile name that should be trimmed in the panel {i}", Url = Video })
            .ToList();
        using var panel = new Panel(profiles, profiles[29]);
        panel.Control.MaxListHeight = 240;
        panel.Control.UpdateLayout();
        panel.Control.FocusHighlight();

        var scroll = UiInput.Descendants<ScrollViewer>(panel.List).Single();
        Assert.InRange(panel.List.ActualHeight, 1, 240);
        Assert.True(scroll.ExtentHeight > scroll.ViewportHeight);
        Assert.True(scroll.VerticalOffset > 0, "the active profile must be scrolled into view");
        var name = UiInput.Descendants<TextBlock>(panel.List).First(t => t.Name == "RowName");
        Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
        Assert.Equal(356, ((FrameworkElement)panel.Control.Content).ActualWidth);
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Rows_stay_readable_on_the_highlight_in_every_theme(string themeId) => StaTestThread.Invoke(() =>
    {
        var settings = new AppSettings();
        settings.Theme.ThemeId = themeId;
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        try
        {
            // Too dark to see on any tile unless the contrast rule lifts it.
            var profiles = new List<Profile> { new() { Name = "Dark", Url = Video, AccentColor = "#101418" } };
            using var panel = new Panel(profiles, profiles[0]);
            var highlight = ((SolidColorBrush)Application.Current.FindResource("SurfaceHover")).Color;

            foreach (var text in new[] { "RowName", "RowDetail" })
            {
                var color = ((SolidColorBrush)panel.Part<TextBlock>(0, text).Foreground).Color;
                Assert.True(ThemeColors.ContrastRatio(color, highlight) >= 4.5, $"{themeId} {text}");
            }

            var icon = UiInput.Descendants<LineIcon>(panel.Rows[0]).First();
            var tile = UiInput.Descendants<Border>(panel.Rows[0]).First(b => b.Width == 30);
            Assert.True(ThemeColors.ContrastRatio(
                ((SolidColorBrush)icon.Foreground!).Color, ((SolidColorBrush)tile.Background).Color) >= 3.0);
            var check = (SolidColorBrush)panel.Part<LineIcon>(0, "RowCheck").Foreground!;
            Assert.True(ThemeColors.ContrastRatio(check.Color, highlight) >= 3.0);
        }
        finally
        {
            ThemeResourceApplier.Apply(Application.Current.Resources, new AppSettings().Theme);
        }
    });
}
