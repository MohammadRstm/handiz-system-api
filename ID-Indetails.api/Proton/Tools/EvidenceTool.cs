using System.ComponentModel;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Proton.Ui;

namespace ID_Indetails.api.Proton.Tools;

public sealed record ShowEvidenceInput
{
    [Description("The place whose page has the figures your main conclusion names: a shown.place from a result in this conversation, such as s3. " +
        "Leave it out when you worked the conclusion out yourself and no page shows it.")]
    public string? Main { get; init; }

    [Description("Up to 3 other places (shown.place) the user may want to check, best first: each backs a point of its own, or is what you worked your conclusion out from.")]
    public IReadOnlyList<string>? Links { get; init; }
}

/// <summary>
/// The page behind an answer (26 December 2026). The model only picks from the places its lookups returned
/// (<see cref="ProtonShownNote.Place"/>), so it can't point at a page that shows something else; the toolbox opens them
/// with the open tools' own checks, and the app decides whether the person is moved.
/// </summary>
public sealed class ShowEvidenceTool : ProtonTool<ShowEvidenceInput>
{
    public override string Name => "show_evidence";

    public override string Description =>
        "Show the user the page behind your answer. Call it once, alone, when your lookups are done and just before you write an answer that explains, " +
        "compares or judges something, or sets out how a period's figures split: main is the one place your main conclusion rests on, links are up to 3 others. The app opens the main page beside " +
        "the chat, or offers it as a button when the user is in the middle of something. Not for a single fact, a how-to, a change, or when the user " +
        "asked you to open something (use the open tools).";

    // anyone who uses Proton: each place is opened through the open tools, which check it for this user
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override Task<ProtonToolOutput> RunAsync(ShowEvidenceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        ProtonHeldPlace Held(string id) => context.Place(id) ?? throw new ProtonToolInputException(
            $"There is no place \"{id}\". Use a shown.place from a result in this conversation; a result whose fit is nowhere has none.");

        var links = input.Links ?? [];
        if (links.Count > ProtonEvidenceRules.MaxLinks)
        {
            throw new ProtonToolInputException($"At most {ProtonEvidenceRules.MaxLinks} links: only the ones that add something.");
        }

        var asked = new ProtonEvidenceAsked(input.Main is { } main ? Held(main) : null, links.Select(Held).ToList());
        if (asked is { Main: null, Links.Count: 0 })
        {
            throw new ProtonToolInputException("Name a main place, or links. With neither there is nothing to show: write your answer.");
        }

        // the toolbox opens them (ProtonToolbox.ShowEvidenceAsync)
        return Task.FromResult(ProtonToolOutput.Of(new { }) with { Evidence = asked });
    }
}
