using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>
/// What Proton changed (roadmap item 9): the changes confirmed through Proton, and putting one back. Undoing proposes
/// the reverse change as a new card, worked out in code from the card that was confirmed, in the conversation the change
/// came from. The reverse is the same tool the other way: its own checks run (a change that moved on since is refused),
/// and nothing changes until the user confirms it.
/// </summary>
public sealed class ProtonChangesService(
    IProtonActionRepository actions,
    ProtonToolbox toolbox,
    IEnumerable<IProtonTool> tools,
    IPermissionService permissions,
    IClock clock)
{
    public const int MaxListed = 200;

    /// <summary>A change that can be put back with one card: the tool and the input that propose it.</summary>
    public sealed record Undo(string Tool, JsonObject Input);

    public async Task<ProtonChangesResponse> ListAsync(long userId, ProtonChangesQuery query, CancellationToken cancellationToken)
        => (await ListWithUndoAsync(userId, query, cancellationToken)).Changes;

    /// <summary>The changes, and for each the caller can put back, the card that would.</summary>
    public async Task<(ProtonChangesResponse Changes, IReadOnlyDictionary<Guid, Undo> Undos)> ListWithUndoAsync(
        long userId, ProtonChangesQuery query, CancellationToken cancellationToken)
    {
        if (query.Everyone && !(await permissions.GetAccessAsync(userId, cancellationToken)).Has(PermissionCodes.ProtonBudgetManage))
        {
            throw new ForbiddenException(ErrorCodes.Forbidden, "Only those who manage Proton see everyone's changes.");
        }

        var rows = await actions.ChangesAsync(query.Everyone ? null : userId, clock.UtcNow.AddDays(-query.Days), MaxListed, cancellationToken);
        var undos = new Dictionary<Guid, Undo>();
        var items = new List<ProtonChangeResponse>();
        foreach (var (action, who) in rows)
        {
            // only one's own change is put back: the card is theirs to confirm, under their access
            var undo = action.UserId == userId ? UndoOf(action) : null;
            if (undo is not null)
            {
                undos[action.PublicId] = undo;
            }

            items.Add(Item(action, query.Everyone ? who : null, undo is not null));
        }

        return (new ProtonChangesResponse(query.Days, items), undos);
    }

    /// <summary>Proposes the card that puts one of the caller's changes back. Anyone else's reads as not found.</summary>
    public async Task<ProtonUndoResponse> UndoAsync(ClaimsPrincipal caller, long userId, Guid actionId, CancellationToken cancellationToken)
    {
        var action = await actions.FindAsync(actionId, cancellationToken);
        if (action is null || action.UserId != userId)
        {
            throw new NotFoundException(ErrorCodes.ProtonActionNotFound, "Change not found.");
        }

        if (UndoOf(action) is not { } undo)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonUndoUnavailable, action.Status == ProtonActionStatus.Succeeded
                ? "This change can't be put back from here: make the change you want in the app, or ask Proton for it."
                : "Only a change that was made can be put back.");
        }

        var session = await toolbox.OpenAsync(caller, userId, new ProtonOrigin(action.ConversationId, action.Model, action.PromptVersion), cancellationToken);
        // The reverse is worked out in code from the card the user confirmed, never by a model: what it names was on
        // that card, so those are the user's words for it.
        session.Context.Turn = ProtonTurnOrigin.Typed;
        session.Context.UserWords = WordsOf(ProtonActionService.Preview(action));
        var result = await session.RunAsync(undo.Tool, JsonSerializer.SerializeToElement(undo.Input), cancellationToken);
        return result.Pending is { } card
            ? new ProtonUndoResponse(action.ConversationId, card)
            : throw new BusinessRuleException(ErrorCodes.ProtonUndoUnavailable, RefusalOf(result));
    }

    private Undo? UndoOf(ProtonAction action)
    {
        if (action.Status != ProtonActionStatus.Succeeded
            || tools.OfType<IProtonActionTool>().FirstOrDefault(t => t.Name == action.Tool) is not { } tool
            || ProtonActionService.CallOf(action) is not { } call)
        {
            return null;
        }

        return tool.UndoInput(call.Args) is { } input ? new Undo(tool.Name, input) : null;
    }

    private static ProtonChangeResponse Item(ProtonAction action, string? who, bool canUndo)
    {
        var preview = ProtonActionService.Preview(action);
        var scheduled = action.Status == ProtonActionStatus.Scheduled;
        return new ProtonChangeResponse(
            action.PublicId,
            action.Tool,
            preview?.Title ?? action.Tool,
            preview?.Changes ?? [],
            preview?.Area,
            action.Status,
            scheduled ? action.RunAt : action.FinishedAt,
            action.ResultType,
            action.ResultId,
            who,
            canUndo);
    }

    private static string WordsOf(ProtonPreview? preview)
        => preview is null ? string.Empty
            : string.Join('\n', preview.Changes.Select(c => $"{c.Label}: {c.Before} {c.After}").Prepend(preview.Title));

    /// <summary>Why the reverse card wasn't made, in the tool's words (they are written for the user).</summary>
    private static string RefusalOf(ProtonToolResult result)
    {
        try
        {
            if (JsonNode.Parse(result.Content)?["message"]?.GetValue<string>() is { Length: > 0 } message)
            {
                return message;
            }
        }
        catch (JsonException)
        {
        }

        return "It can't be put back now: the record may have changed since.";
    }
}
