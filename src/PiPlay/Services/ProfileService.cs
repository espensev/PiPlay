using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Services;

/// <summary>Result of <see cref="ProfileService.Update"/> (the Phase 2 edit path).</summary>
public enum ProfileUpdateOutcome
{
    /// <summary>The named profile was found and replaced in place.</summary>
    Updated,
    /// <summary>No profile matched the original name; nothing changed.</summary>
    NotFound,
    /// <summary>The edited name now matches a different existing profile; nothing changed.
    /// The caller must resolve it (overwrite or cancel) and retry with <c>overwrite: true</c>.</summary>
    NameConflict,
}

/// <summary>
/// Basic profile management for the MVP (spec 17): find, upsert (overwrite by name),
/// remove, and graceful URL validation. Phase 2 adds <see cref="Update"/> for the edit path.
/// Profiles live in <see cref="AppSettings.Profiles"/>; persistence is owned by
/// <see cref="SettingsService"/>.
/// </summary>
public static class ProfileService
{
    public static Profile? Find(AppSettings settings, string name) =>
        settings.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Build the profile saved by the toolbar quick-save action: refresh the URL and, when a Popout
    /// is open, its live pin/layout state (<paramref name="topmost"/>/<paramref name="defaultBounds"/>),
    /// while preserving profile-specific options that quick-save does not expose. Without a live
    /// Popout both captures are null: a new profile inherits, an overwrite keeps its own saved values.
    /// </summary>
    public static Profile CreateQuickSaveProfile(
        Profile? existing,
        string name,
        string url,
        bool? topmost,
        string? defaultAccentColor = null,
        PlacementData? defaultBounds = null) => new()
    {
        Name = name,
        Url = url,
        Mode = existing?.Mode,
        Presentation = existing?.Presentation,
        AccentColor = existing is not null
            ? existing.AccentColor
            : NormalizeAccentForStorage(defaultAccentColor),
        Topmost = topmost ?? existing?.Topmost,
        FadeEnabled = existing?.FadeEnabled,
        Bounds = existing is not null
            ? (defaultBounds ?? existing.Bounds)
            : defaultBounds,
    };

    /// <summary>
    /// Whether <paramref name="profile"/> governs the current Popout target by matching either
    /// its playlist ID (staying matched across all tracks in a saved playlist/mix) or its video ID.
    /// </summary>
    public static bool MatchesTarget(Profile? profile, string? targetVideoId, string? targetPlaylistId)
    {
        if (profile is null || !YouTubeUrlHelper.TryParse(profile.Url, out var profileTarget))
            return false;

        if (!string.IsNullOrEmpty(profileTarget.PlaylistId) && !string.IsNullOrEmpty(targetPlaylistId)
            && string.Equals(profileTarget.PlaylistId, targetPlaylistId, StringComparison.Ordinal))
        {
            return true;
        }

        return !string.IsNullOrEmpty(profileTarget.VideoId) && !string.IsNullOrEmpty(targetVideoId)
            && string.Equals(profileTarget.VideoId, targetVideoId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolve per-profile Popout launch overrides (<see cref="Profile.Topmost"/>,
    /// <see cref="Profile.FadeEnabled"/>, and <see cref="Profile.Bounds"/>) when the active profile's
    /// target video or playlist matches the popout launch target, falling back per field to the
    /// global <paramref name="player"/> defaults (REQ-PROFILE-01).
    /// </summary>
    public static (bool Topmost, bool FadeEnabled, PlacementData? Placement) ResolveLaunchOverrides(
        Profile? activeProfile,
        string? targetVideoId,
        PlayerSettings player,
        string? targetPlaylistId = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (MatchesTarget(activeProfile, targetVideoId, targetPlaylistId))
        {
            return (
                activeProfile!.Topmost ?? player.Topmost,
                activeProfile.FadeEnabled ?? player.FadeEnabled,
                activeProfile.Bounds ?? player.Placement);
        }

        return (player.Topmost, player.FadeEnabled, player.Placement);
    }

    /// <summary>Insert or overwrite a profile by name (case-insensitive), keeping its list position
    /// when overwriting. Returns true if an existing one was replaced.</summary>
    public static bool Save(AppSettings settings, Profile profile)
    {
        var index = settings.Profiles.FindIndex(
            p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            settings.Profiles.Add(profile);
            return false;
        }
        settings.Profiles[index] = profile;
        return true;
    }

    public static bool Remove(AppSettings settings, string name)
    {
        var existing = Find(settings, name);
        if (existing is null) return false;
        settings.Profiles.Remove(existing);
        return true;
    }

    /// <summary>
    /// Edit the profile stored under <paramref name="originalName"/> in place, preserving its
    /// list position. If the edited name now matches a
    /// *different* existing profile, returns <see cref="ProfileUpdateOutcome.NameConflict"/> and
    /// makes no change unless <paramref name="overwrite"/> is set — then the colliding profile is
    /// removed and the edited profile keeps the original's slot. The caller surfaces the
    /// overwrite/rename prompt (spec 17: duplicate names prompt instead of silent clutter).
    /// </summary>
    public static ProfileUpdateOutcome Update(
        AppSettings settings, string originalName, Profile updated, bool overwrite = false)
    {
        var list = settings.Profiles;
        var index = list.FindIndex(p => string.Equals(p.Name, originalName, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return ProfileUpdateOutcome.NotFound;

        // A rename that lands on a DIFFERENT existing profile is a collision.
        var collision = list.FindIndex(p => string.Equals(p.Name, updated.Name, StringComparison.OrdinalIgnoreCase));
        if (collision >= 0 && collision != index)
        {
            if (!overwrite) return ProfileUpdateOutcome.NameConflict;
            list.RemoveAt(collision);
            if (collision < index) index--;   // removing an earlier item shifts our slot down
        }

        list[index] = updated;
        return ProfileUpdateOutcome.Updated;
    }

    /// <summary>Validate a profile URL. Broken URLs must fail gracefully, even in the MVP (spec 17).</summary>
    public static (bool Ok, string? Error) ValidateUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return (false, "Enter a YouTube URL.");
        if (!YouTubeUrlHelper.IsSupportedProfileUrl(url, out _))
            return (false, "Enter a supported YouTube URL.");
        return (true, null);
    }

    public static bool ValidateAccent(string? hex) =>
        hex is null || ThemeCatalog.IsValidHex(hex);

    public static string? NormalizeAccentForStorage(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || !ThemeCatalog.IsValidHex(hex)) return null;
        return ThemeCatalog.NormalizeAccentColor(hex);
    }
}
