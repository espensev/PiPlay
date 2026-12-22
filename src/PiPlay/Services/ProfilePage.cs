using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>What a YouTube address opens.</summary>
public enum ProfilePageKind { Video, Playlist, Mix, Channel, Search, Page, Home }

/// <summary>Pure rules for naming a profile's page and matching it to the page that is open now.</summary>
public static class ProfilePage
{
    /// <summary>Null when the address is not a YouTube page a profile can open.</summary>
    public static ProfilePageKind? KindOf(string? url)
    {
        if (!YouTubeUrlHelper.IsSupportedProfileUrl(url, out var normalized)) return null;
        if (YouTubeUrlHelper.TryParse(url, out var target))
        {
            if (string.IsNullOrEmpty(target.PlaylistId)) return ProfilePageKind.Video;
            return IsMix(target.PlaylistId) ? ProfilePageKind.Mix : ProfilePageKind.Playlist;
        }

        var uri = new Uri(normalized);
        var segments = Segments(uri);
        if (segments.Length == 0)
            return uri.Host.StartsWith("music.", StringComparison.OrdinalIgnoreCase)
                ? ProfilePageKind.Page
                : ProfilePageKind.Home;
        if (ChannelKey(segments) is not null) return ProfilePageKind.Channel;
        return segments[0].Equals("results", StringComparison.OrdinalIgnoreCase)
            ? ProfilePageKind.Search
            : ProfilePageKind.Page;
    }

    /// <summary>
    /// Home is the one YouTube page that says nothing about what to come back to; the Home button
    /// already opens it.
    /// </summary>
    public static bool IsSavable(string? url) => KindOf(url) is { } kind && kind != ProfilePageKind.Home;

    /// <summary>True when the page plays, so opening the profile can pop it out.</summary>
    public static bool IsPlayable(ProfilePageKind? kind) =>
        kind is ProfilePageKind.Video or ProfilePageKind.Playlist or ProfilePageKind.Mix;

    /// <summary>
    /// Whether the open page is the saved one. A playlist or Mix stays the same page while its
    /// tracks advance. A saved video still matches when it plays inside a list.
    /// </summary>
    public static bool IsSamePage(string? savedUrl, string? currentUrl)
    {
        if (YouTubeUrlHelper.TryParse(savedUrl, out var saved))
        {
            if (!YouTubeUrlHelper.TryParse(currentUrl, out var current)) return false;
            return string.IsNullOrEmpty(saved.PlaylistId)
                ? string.Equals(saved.VideoId, current.VideoId, StringComparison.Ordinal)
                : string.Equals(saved.PlaylistId, current.PlaylistId, StringComparison.Ordinal);
        }

        if (YouTubeUrlHelper.TryParse(currentUrl, out _)
            || !YouTubeUrlHelper.IsSupportedProfileUrl(savedUrl, out var savedText)
            || !YouTubeUrlHelper.IsSupportedProfileUrl(currentUrl, out var currentText))
            return false;

        var (a, b) = (new Uri(savedText), new Uri(currentText));
        if (IsMusic(a) != IsMusic(b)) return false;
        var (left, right) = (Segments(a), Segments(b));
        if (ChannelKey(left) is { } channel)
            return string.Equals(channel, ChannelKey(right), StringComparison.OrdinalIgnoreCase);
        return left.SequenceEqual(right, StringComparer.Ordinal)
            && string.Equals(a.Query, b.Query, StringComparison.Ordinal);
    }

    /// <summary>
    /// The profile that already holds the open page, if any. The active profile wins, then a saved
    /// list over a saved video, because the list is what keeps playing.
    /// </summary>
    public static Profile? FindSaved(IEnumerable<Profile> profiles, string? currentUrl, Profile? active)
    {
        if (active is not null && IsSamePage(active.Url, currentUrl)) return active;
        return profiles
            .Where(p => IsSamePage(p.Url, currentUrl))
            .OrderBy(p => KindOf(p.Url) == ProfilePageKind.Video ? 1 : 0)
            .FirstOrDefault();
    }

    /// <summary>
    /// A short name from a page title: what stands before its first separator, without a trailing
    /// "(...)" or "[...]". A " - " stays, because song titles use it for "Artist - Song".
    /// </summary>
    public static string SuggestName(string? title)
    {
        const int longest = 40;
        var name = (title ?? string.Empty).Trim();

        var cut = new[] { " \u2014 ", " \u2013 ", " | ", " \u2022 ", " \u00B7 " }
            .Select(separator => name.IndexOf(separator, Math.Min(3, name.Length), StringComparison.Ordinal))
            .Where(at => at >= 0)
            .DefaultIfEmpty(-1)
            .Min();
        if (cut >= 0) name = name[..cut].TrimEnd();

        if (name.Length > 0 && name[^1] is ')' or ']')
        {
            var open = name.LastIndexOf(name[^1] == ')' ? '(' : '[');
            if (open > 0) name = name[..open].TrimEnd();
        }

        if (name.Length <= longest) return name;
        var space = name.LastIndexOf(' ', longest);
        return name[..(space > 0 ? space : longest)].TrimEnd();
    }

    public static string Label(ProfilePageKind? kind) => kind switch
    {
        ProfilePageKind.Video => "Video",
        ProfilePageKind.Playlist => "Playlist",
        ProfilePageKind.Mix => "Mix",
        ProfilePageKind.Channel => "Channel",
        ProfilePageKind.Search => "Search",
        ProfilePageKind.Home => "YouTube home",
        ProfilePageKind.Page => "YouTube page",
        _ => "Address not supported",
    };

    /// <summary>One line saying what the profile opens and which defaults it overrides.</summary>
    public static string Describe(Profile profile)
    {
        var kind = KindOf(profile.Url);
        var parts = new List<string> { Label(kind) };
        if (!IsPlayable(kind))
        {
            if (kind is not null) parts.Add("Opens in this window");
            return string.Join(" · ", parts);
        }

        switch (PopoutPresentationPolicy.NormalizeProfilePresentation(profile.Presentation))
        {
            case PopoutPresentationPolicy.ProfilePresentationStandard: parts.Add("Standard"); break;
            case PopoutPresentationPolicy.ProfilePresentationFocused: parts.Add("Focused"); break;
        }
        if (profile.Topmost is { } onTop) parts.Add(onTop ? "On top" : "Not on top");
        if (profile.Bounds is not null) parts.Add("Own window");
        return string.Join(" · ", parts);
    }

    // RDCLAK lists are YouTube Music's curated playlists, not a radio.
    private static bool IsMix(string listId) =>
        listId.StartsWith("RD", StringComparison.Ordinal)
        && !listId.StartsWith("RDCLAK", StringComparison.Ordinal);

    private static bool IsMusic(Uri uri) => uri.Host.StartsWith("music.", StringComparison.OrdinalIgnoreCase);

    private static string[] Segments(Uri uri) =>
        uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The part of the path that names a channel, whichever of its tabs is open.</summary>
    private static string? ChannelKey(string[] segments)
    {
        if (segments.Length == 0) return null;
        if (segments[0].Length > 1 && segments[0][0] == '@') return segments[0];
        return segments.Length > 1 && segments[0] is "channel" or "c" or "user"
            ? $"{segments[0]}/{segments[1]}"
            : null;
    }
}
