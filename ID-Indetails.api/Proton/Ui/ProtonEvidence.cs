using ID_Indetails.api.Proton.Actions;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>A place one of this chat's lookups shows on, held under the id the model names it by ("s3").</summary>
public sealed record ProtonHeldPlace(string Id, ProtonShownFit Fit, string? Why, ProtonResultPlace Place);

/// <summary>What the model chose to show with its answer, before anything is opened: places its own lookups gave it.</summary>
public sealed record ProtonEvidenceAsked(ProtonHeldPlace? Main, IReadOnlyList<ProtonHeldPlace> Links);

/// <param name="Opens">What opens it, as the open tools would for this person.</param>
/// <param name="Differs">How the page differs from what the answer says; null when it shows exactly that.</param>
public sealed record ProtonEvidencePlace(ProtonUiCommand Opens, ProtonShownFit Fit, string? Differs);

/// <summary>
/// Where an answer's figures show (26 December 2026): the page its main conclusion is on, which the app may open beside
/// the chat, and up to three others behind it, which it only offers. Whether the page opens or is offered as a button is
/// the app's to decide: it knows what the person is in the middle of.
/// </summary>
/// <param name="Main">Null when no page shows the conclusion, or when the person isn't to be moved.</param>
public sealed record ProtonEvidence(ProtonEvidencePlace? Main, IReadOnlyList<ProtonEvidencePlace> Links);

/// <summary>What may stand as an answer's main page, whatever the model asked for.</summary>
public static class ProtonEvidenceRules
{
    public const int MaxLinks = 3;

    /// <summary>
    /// The evidence of the places that opened for this person, each once. A page that only has what a conclusion was
    /// worked out from, or a window over a page, is never the main one: it is offered. Null when none opened.
    /// </summary>
    public static ProtonEvidence? Of(ProtonEvidencePlace? main, IReadOnlyList<ProtonEvidencePlace> links)
    {
        var places = (main is null ? links : links.Prepend(main)).DistinctBy(p => p.Opens).ToList();
        if (places.Count == 0)
        {
            return null;
        }

        return main is { Fit: ProtonShownFit.Exact or ProtonShownFit.Near } && IsPage(main.Opens)
            ? new ProtonEvidence(main, places.Skip(1).Take(MaxLinks).ToList())
            : new ProtonEvidence(null, places.Take(MaxLinks).ToList());
    }

    /// <summary>The same places, all of them offered: the person asked to go somewhere themselves, or has a card to answer.</summary>
    public static ProtonEvidence OnlyOffered(ProtonEvidence evidence) => Of(null, evidence.Main is { } main ? [main, .. evidence.Links] : evidence.Links)!;

    /// <summary>A page or one of its tabs. Everything else opens over a page, which nobody expects without asking.</summary>
    private static bool IsPage(ProtonUiCommand opens)
        => opens.Type is ProtonUiCommandType.OpenProject or ProtonUiCommandType.OpenClient or ProtonUiCommandType.OpenPerson or ProtonUiCommandType.OpenPage
            || opens is { Type: ProtonUiCommandType.OpenSurface, Surface: ProtonSurface.CompanyOverviewTab or ProtonSurface.SettingsSection };
}
