using System.ComponentModel;
using System.Text.Json.Nodes;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;

namespace ID_Indetails.api.Proton.Tools;

public sealed record ProtonChangesInput
{
    [Description("True for everyone's changes, with whose they are (only for those who manage Proton); leave out for the user's own.")]
    public bool? Everyone { get; init; }

    [Description("How many days back (1 to 90, 30 by default).")]
    public int? Days { get; init; }
}

/// <summary>One change, and when it can be put back, the card tool and input that would.</summary>
public sealed record ProtonChangeRow(ProtonChangeResponse Change, string? UndoTool, JsonObject? UndoInput);

public sealed record ProtonChanges(int Days, IReadOnlyList<ProtonChangeRow> Items, string Note);

/// <summary>
/// What Proton changed (roadmap item 9), as GET /api/proton/changes returns it, with the card that puts each of the
/// user's own back: the same tool the other way, so the model proposes it like any card.
/// </summary>
// The changes service reads every tool to find the card that puts a change back, so it is resolved when the tool runs,
// as list_proton_actions does: taking it in the constructor would make the tools depend on themselves.
public sealed class ListProtonChangesTool(IServiceProvider services) : ProtonReadTool<ProtonChangesInput>
{
    public override string Name => "list_proton_changes";

    public override string Description =>
        "What was changed through you: the user's changes confirmed on your cards (or done at once) in the last days, newest " +
        "first, each with what its card showed (before and after), and those confirmed for a later time still waiting. With " +
        "everyone (only for those who manage Proton), everyone's, with whose. Use it for \"what did you change\", \"what did " +
        "Proton do this week\", \"undo that\", \"put it back\". A change with undo_tool can be put back with one card: call " +
        "that tool with exactly undo_input.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.Changes));

    protected override ProtonShown ShownOf(ProtonChangesInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(input.Everyone == true
            ? ProtonResultPlace.OnPage(ProtonPage.ProtonBudget, spot: ProtonSpot.ProtonBudgetChanges)
            : ProtonResultPlace.OnPage(ProtonPage.ProtonChanges)).NearWhen(input.Days is not null, "the page has its own days");

    protected override async Task<ProtonToolOutput> RunAsync(ProtonChangesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new ProtonChangesQuery { Everyone = input.Everyone ?? false, Days = input.Days ?? 30 };
        await context.ValidateAsync(query, cancellationToken);
        var (list, undos) = await services.GetRequiredService<ProtonChangesService>().ListWithUndoAsync(context.Access.UserId, query, cancellationToken);
        var rows = list.Items
            .Select(c => undos.TryGetValue(c.Id, out var undo) ? new ProtonChangeRow(c, undo.Tool, undo.Input) : new ProtonChangeRow(c, null, null))
            .ToList();

        return new ProtonToolOutput(
            new ProtonChanges(list.Days, rows,
                "Say what changed in the card's words, newest first; a scheduled one hasn't run yet (at is when it will). To put one " +
                "back, only when the user asks: call undo_tool with exactly undo_input, which proposes the reverse card for them to " +
                "confirm. No undo_tool: it can't be put back with a card; say so, and offer to open the place to change it by hand. " +
                "The What Proton changed page has an Undo button for the same (open_page proton_changes)."),
            []);
    }
}
