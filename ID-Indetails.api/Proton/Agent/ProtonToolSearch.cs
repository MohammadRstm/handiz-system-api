using System.Text.Json;
using Anthropic.Models.Messages;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// Past <c>Proton:DeferToolsAbove</c> tools, only <see cref="Core"/> is sent in full; the rest are deferred, named in the
/// prompt (<see cref="ProtonToolList"/>) and loaded with <see cref="Name"/> when a question needs them. The search is
/// ours, not the provider's: it knows which tools prepare changes, it finds the same tools for the same words, so it can
/// be tested without a model, and a model call with the provider's own search in it is billed as one prompt twice as long.
/// </summary>
public static class ProtonToolSearch
{
    public const string Name = "search_tools";

    /// <summary>
    /// Searches a question may make without using up its model calls: finding the tool is not yet looking anything up.
    /// Later ones count, so a question that only searches still ends.
    /// </summary>
    public const int FreeRounds = 4;

    private const string NothingFound =
        "No tool matches these words. Go through your list of tools, or try other words. If none of them could tell or do what the " +
        "user asks, say plainly what you can't see or do.";

    /// <summary>For words about something the app has and this person's access leaves out.</summary>
    private static string ClosedToThem(IReadOnlyList<string> closed, IReadOnlyList<string> nearest)
        => $"Closed to this user: {string.Join(", ", closed)}. The app has this, but their access doesn't include it: say so, and don't call it missing."
            + (nearest.Count > 0 ? $" The nearest of their own tools: {string.Join(", ", nearest)}. Load one by its name only if it answers what they asked." : "");

    /// <summary>What the model sees. It isn't one of the app's tools: it reads no data and stands in for no endpoint.</summary>
    public static Tool Definition { get; } = new()
    {
        Name = Name,
        Description =
            "Loads tools from your list of tools so that you can call them: the ones found can be called in your next step. Give their exact names, " +
            "several at once, or words for what you need. It looks through tools only, never the company's data (find does that).",
        InputSchema = new InputSchema
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["query"] = JsonSerializer.SerializeToElement(new
                {
                    type = "string",
                    description = "Exact names (\"get_payment_history list_exchange_rates\"), or words for one thing you need (\"exchange rate\", \"propose meeting\").",
                }),
                ["limit"] = JsonSerializer.SerializeToElement(new
                {
                    type = "integer",
                    description = $"Tools to load for words, 1 to {ProtonToolIndex.MaxResults} (default {ProtonToolIndex.DefaultResults}).",
                }),
            },
            Required = ["query"],
        },
    };

    /// <summary>
    /// A search's result as the model gets it: references to the tools found, which the provider turns into their
    /// definitions, or words when there are none. The provider takes one or the other, never both together.
    /// </summary>
    internal static (ToolResultBlockParam Result, IReadOnlyList<string> Found) Answer(ToolUseBlock search, ProtonToolFinder finder)
    {
        var query = search.Input.TryGetValue("query", out var asked) && asked.ValueKind == JsonValueKind.String ? asked.GetString()! : "";
        int? limit = search.Input.TryGetValue("limit", out var most) && most.ValueKind == JsonValueKind.Number && most.TryGetInt32(out var number) ? number : null;
        var found = finder.Find(query, limit);
        if (finder.ClosedFor(query) is { Count: > 0 } closed)
        {
            return (new ToolResultBlockParam { ToolUseID = search.ID, Content = ClosedToThem(closed, found) }, []);
        }

        return (new ToolResultBlockParam
        {
            ToolUseID = search.ID,
            Content = found.Count == 0 ? NothingFound : found.Select(name => (Block)new ToolReferenceBlockParam { ToolName = name }).ToList(),
        }, found);
    }

    /// <summary>
    /// The tools sent in full: what most questions start with, which is finding a record, the overviews and the analyses
    /// behind most "how is it going" questions, moving around the app and offering options.
    /// </summary>
    public static readonly IReadOnlySet<string> Core = new HashSet<string>(StringComparer.Ordinal)
    {
        "find", "get_attention", "list_projects", "get_project", "list_clients", "get_client", "get_person",
        "get_domain_dashboard", "get_recent_activity",
        "compare_work", "compare_money", "get_money_by_month", "summarize_changes", "review_project", "get_project_financials", "get_time_summary",
        "get_person_work", "list_work_entries",
        "open_record", "open_page", "open_surface", "offer_choices", "suggest_replies", "present_data", "add_up", "calculate", "refresh_page",
        // the part of the page the user is on: offered with the open tools, whose spots it describes
        "show_spot",
        // the page behind an explanation: chosen as the answer is about to be written, so never behind a search
        "show_evidence",
        // the user's yes or no to a waiting card, in their own words: acted on first, so never behind a search
        "confirm_action", "cancel_action",
        // Proton's own notes about the user, saved by its own judgment: it can't search for a tool it doesn't know it needs
        "save_to_memory", "forget_from_memory",
        // what it keeps track of for the user, started and closed by its own judgment of what they said
        "keep_follow_up", "change_follow_up", "close_follow_up", "list_follow_ups", "cancel_scheduled_change",
        // what a client paid or was invoiced in a period: read together with add_up, so offered with it
        "list_payments", "list_invoices",
        // one project's profitability and where it comes from; its simulator is found through search
        "get_project_financial_summary",
        // the company's cash ahead: any question about the future or an advice on spending starts from it
        "forecast_company_cash",
    };
}
