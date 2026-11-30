namespace PiPlay.Models;

/// <summary>
/// A named saved launch target (spec 17). Nullable fields fall back to the global
/// default per field; non-null fields override it (REQ-PROFILE-01). MVP uses Name + Url;
/// the other fields are carried for Phase 2 profile editing.
/// </summary>
public sealed class Profile
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";

    /// <summary>
    /// Per-profile Popout presentation override. <c>null</c> uses the global
    /// <see cref="PlayerSettings.FocusedPresentation"/> default; <c>"standard"</c> forces the
    /// ordinary watch page and <c>"focused"</c> opts this profile into the media-first overlay.
    /// </summary>
    public string? Presentation { get; set; }

    /// <summary>Optional per-profile identity color. <c>null</c> leaves the aligned identity rail transparent.</summary>
    public string? AccentColor { get; set; }

    public bool? Topmost { get; set; }
    public bool? FadeEnabled { get; set; }
    public PlacementData? Bounds { get; set; }
}
