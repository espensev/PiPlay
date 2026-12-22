using System.Windows.Media;
using PiPlay.Services;

namespace PiPlay.Theme;

/// <summary>
/// Line icons on a 24-unit grid, for symbols the Windows icon font has no clear glyph for.
/// </summary>
public static class AppIcons
{
    public static Geometry Video { get; } = Parse("M4,5.5 H20 V18.5 H4 Z M10,9.2 L15,12 L10,14.8 Z");
    public static Geometry Playlist { get; } = Parse("M4,6 H16 M4,11 H16 M4,16 H10 M14.5,13.5 L20,16.7 L14.5,19.9 Z");
    public static Geometry Mix { get; } = Parse("M3,7 H7 L16,17 H21 M3,17 H7 L9.6,14.1 M13.4,9.9 L16,7 H21 M18.5,4.5 L21,7 L18.5,9.5 M18.5,14.5 L21,17 L18.5,19.5");
    public static Geometry Channel { get; } = Parse("M12,5 A3.6,3.6 0 1 0 12,12.2 A3.6,3.6 0 0 0 12,5 Z M5,19.5 C6.1,16.3 8.7,14.7 12,14.7 S17.9,16.3 19,19.5");
    public static Geometry Page { get; } = Parse("M4,5 H20 V19 H4 Z M4,9.5 H20 M7.5,13 H16.5 M7.5,16 H13");
    public static Geometry None { get; } = Parse("M12,4 A8,8 0 1 0 12,20 A8,8 0 0 0 12,4 Z M6.4,6.4 L17.6,17.6");
    public static Geometry StandardView { get; } = Parse("M3.5,5 H20.5 V19 H3.5 Z M3.5,9.5 H20.5");
    public static Geometry FocusedView { get; } = Parse("M3.5,5 H20.5 V19 H3.5 Z M10,9.2 L15,12 L10,14.8 Z");
    public static Geometry Star { get; } = Parse("M12,3.6 L14.6,8.9 L20.5,9.7 L16.2,13.8 L17.2,19.6 L12,16.9 L6.8,19.6 L7.8,13.8 L3.5,9.7 L9.4,8.9 Z");
    public static Geometry ChevronDown { get; } = Parse("M6,9.5 L12,15.5 L18,9.5");
    public static Geometry Check { get; } = Parse("M5,12.5 L9.5,17 L19,7.5");
    public static Geometry Pencil { get; } = Parse("M4,20 L5.2,15.8 L16,5 L19,8 L8.2,18.8 Z M14,7 L17,10");

    public static Geometry ForKind(ProfilePageKind? kind) => kind switch
    {
        ProfilePageKind.Video => Video,
        ProfilePageKind.Playlist => Playlist,
        ProfilePageKind.Mix => Mix,
        ProfilePageKind.Channel => Channel,
        null => None,
        _ => Page,
    };

    private static Geometry Parse(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
