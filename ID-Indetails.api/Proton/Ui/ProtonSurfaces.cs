using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui.Targets;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>
/// What opening a surface needs: the endpoint whose permission it needs (the one its form saves through, or the one
/// its page reads), the record it is for, the business it lives in, and whether what it does emails someone.
/// </summary>
/// <param name="Words">The model's gloss, as <see cref="ProtonPageSpec.Words"/>.</param>
/// <param name="Endpoint">Null for what every signed-in person may open (Contact the developer, a chat, a settings page they can see).</param>
/// <param name="Record">The kind of record the surface is for, when it is for one: its id must be one the user can see.</param>
/// <param name="OnlyIn">The one business (or service area) it exists in; null for both, or for a company surface.</param>
/// <param name="Company">It lives in the company area, not a business.</param>
/// <param name="EmailsSomeone">Submitting it emails someone outside the app: it opens only on a turn the user typed or said.</param>
public sealed record ProtonSurfaceSpec(
    string Label,
    string Words,
    ProtonEndpoint? Endpoint,
    ProtonRefType? Record = null,
    string? OnlyIn = null,
    bool Company = false,
    bool EmailsSomeone = false)
{
    /// <summary>With <see cref="Record"/>: it opens without one too (log work, a new meeting, optionally on a project).</summary>
    public bool RecordOptional { get; init; }

    /// <summary>Every area has it (a chat, your profile, settings): it opens in the user's own area, a service area included.</summary>
    public bool Everywhere { get; init; }

    /// <summary>It opens on a day (day).</summary>
    public bool TakesDay { get; init; }

    /// <summary>The switches it opens with.</summary>
    public IReadOnlySet<ProtonOpenOption> Options { get; init; } = new HashSet<ProtonOpenOption>();
}

/// <summary>
/// Every form, dialog and drawer Proton can open, and what each needs: each area's catalog in
/// <see cref="ProtonTargets"/>. The app mirrors this list (its surfaces) and maps each to its own route and opener;
/// one-click confirm dialogs are not on it, so they can't be opened.
/// </summary>
public static class ProtonSurfaces
{
    public static IReadOnlyDictionary<ProtonSurface, ProtonSurfaceSpec> All => ProtonTargets.Surfaces;
}
