using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Tools;
using Speaker = Anthropic.Models.Messages.Role;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>One model call of a question, as its run log tells it.</summary>
/// <param name="Model">The everyday model or the analysis model (Proton:Analysis).</param>
/// <param name="Stop">The provider's stop reason, or "failed" when no whole reply came.</param>
/// <param name="Tools">It could still look things up.</param>
/// <param name="Thinking">Of the output tokens, the ones spent reasoning; the reasoning itself is never kept.</param>
internal sealed record ProtonModelCall(string Model, string Stop, bool Tools, int Input, int CacheRead, int CacheWrite, int Output, int? Thinking, int Ms);

/// <summary>
/// How a question ran, which limits it met and why it ended: kept with its usage row (<see cref="ProtonUsage.Diagnostics"/>)
/// and written as one line in the server's log. Names of tools, counts, times and money only: never the question, the
/// answer, a tool's input or data, or the model's reasoning.
/// </summary>
internal static class ProtonRunLog
{
    /// <summary>What the usage row's own columns don't say.</summary>
    public static string Diagnostics(ProtonTurn turn, ProtonExecutionBudget budget, ProtonUsage record, ProtonModelPicker models, ProtonConversation conversation, ProtonQuestion question)
    {
        var limits = budget.Limits;
        var calls = turn.ToolCalls;
        return ProtonJson.Serialize(new
        {
            // of the model that answered, which is the row's own
            effort = models.Current.Effort,
            // when the question turned out to be analysis and why; started is false when the budget had no room for it
            analysis = models.Switch is { } switched
                ? new
                {
                    reason = switched.Reason,
                    started = switched.Started,
                    fell_back = models.FellBack,
                    after_found = switched.Found,
                    at_model_call = switched.ModelCall,
                    at_ms = (int)switched.At.TotalMilliseconds,
                }
                : null,
            // why the lookups ended before the model chose to answer; left out when it chose to
            ended_by = turn.Ended,
            recovery = turn.Recovery is { } asked ? new { after = asked, answered = !turn.WrittenByApp && record.Outcome != ProtonOutcome.Failed } : null,
            answer_by = record.Outcome == ProtonOutcome.Failed ? null : turn.WrittenByApp ? "app" : "model",
            budget = new
            {
                stage = budget.Stage,
                escalation = budget.Escalation is { } grew
                    ? new { reason = grew.Reason, after_lookups = grew.Lookups, at_model_call = grew.ModelCall, at_ms = (int)grew.At.TotalMilliseconds }
                    : null,
                lookups = budget.Lookups,
                lookups_limit = limits.ToolCalls,
                calculations = budget.Calculations,
                calculations_limit = budget.MaxCalculations,
                model_calls = turn.ModelCalls.Count,
                model_calls_limit = limits.ModelCalls,
                // of those, the ones the limit doesn't count
                model_calls_searching = turn.SearchRounds,
                heavy_limit = limits.HeavyToolCalls,
                seconds_limit = (int)limits.Time.TotalSeconds,
                repeated = budget.Repeated,
            },
            tools = new
            {
                attempted = calls.Count,
                completed = calls.Count(c => c.Status == ProtonToolStatus.Ok),
                rejected = calls.Count(c => c.Status is ProtonToolStatus.Refused or ProtonToolStatus.Forbidden or ProtonToolStatus.Invalid),
                rejected_at_limit = turn.Refused,
                failed = calls.Count(c => c.Status is ProtonToolStatus.Failed or ProtonToolStatus.Timeout or ProtonToolStatus.NotFound),
                ms = calls.Sum(c => c.ElapsedMs),
                calls = calls.Select(c => new { tool = c.Tool, status = c.Status, ms = c.ElapsedMs }),
            },
            // the tools each search loaded; the words searched for stay out, they can repeat the question
            tool_searches = turn.ToolSearches.Count == 0 ? null : turn.ToolSearches,
            model_calls = turn.ModelCalls,
            // What the model held after its last call: not what was billed, which is every call's prompt added up (the
            // row's token columns, cached ones apart). Null when the provider worked inside that call; the chat's own
            // size is measured after the answer and added as "upkeep" (ProtonContextKeeper).
            context_tokens = turn.ContextTokens,
            provider_calls = turn.ProviderCalls,
            web_searches = turn.WebSearches,
            summarised_questions = conversation.SummarisedQuestions,
            figures = Figures(turn, conversation),
            // the second look at an analytical answer, which the tokens and cost of the row include; null when it had none
            second_look = turn.Look,
            rolled_over = question.RolledOver,
            // said in a voice note, and otherwise answered like a typed question
            voice_note = question.Request.VoiceNote ? true : (bool?)null,
            first_reply_ms = turn.FirstReplyMs,
            ms = turn.ElapsedMs,
        });
    }

    /// <summary>
    /// How many of the answer's figures nothing the model was given holds (<see cref="ProtonFigureCheck"/>). Null for an
    /// answer the app wrote, and for one that searched the web, whose pages come encrypted.
    /// </summary>
    private static ProtonFigures? Figures(ProtonTurn turn, ProtonConversation conversation)
        => turn.Outcome != ProtonOutcome.Answered || turn.WrittenByApp || turn.WebSearches > 0
            ? null
            : ProtonFigureCheck.Of(turn.Answer, Given(turn, conversation));

    /// <summary>All an answer could rest on, in words: the chat, the question and what its lookups returned. The model's own words this turn are left out, or an answer would vouch for itself.</summary>
    public static IEnumerable<string> Given(ProtonTurn turn, ProtonConversation conversation)
        => conversation.Messages.Concat(turn.Messages.Where(m => m.Role == Speaker.User)).SelectMany(m => Words(JsonSerializer.SerializeToElement(m)));

    private static readonly IReadOnlySet<string> NotWords = new HashSet<string>(StringComparer.Ordinal) { "id", "tool_use_id", "type", "signature", "data", "encrypted_content" };

    private static IEnumerable<string> Words(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.String => [json.GetString()!],
        JsonValueKind.Number => [json.GetRawText()],
        JsonValueKind.Array => json.EnumerateArray().SelectMany(Words),
        JsonValueKind.Object => json.EnumerateObject().Where(p => !NotWords.Contains(p.Name)).SelectMany(p => Words(p.Value)),
        _ => [],
    };

    /// <summary>The saved row's line for the log: its diagnostics with the ids, tokens and cost the row holds beside them.</summary>
    public static string Line(ProtonUsage record)
    {
        var line = new JsonObject
        {
            ["usage_id"] = record.Id,
            ["conversation_id"] = record.ConversationId,
            ["channel"] = SnakeCaseEnum.ToDb(record.Channel),
            ["model"] = record.Model,
            ["outcome"] = SnakeCaseEnum.ToDb(record.Outcome),
            ["tokens"] = new JsonObject
            {
                ["input"] = record.InputTokens, ["cache_read"] = record.CacheReadTokens, ["cache_write"] = record.CacheWriteTokens, ["output"] = record.OutputTokens,
            },
            ["cost_usd"] = record.CostUsd,
        };
        foreach (var (name, value) in JsonNode.Parse(record.Diagnostics!)!.AsObject())
        {
            line[name] = value?.DeepClone();
        }

        return line.ToJsonString();
    }
}
