using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>One model call of a question, as its run log tells it.</summary>
/// <param name="Stop">The provider's stop reason, or "failed" when no whole reply came.</param>
/// <param name="Tools">It could still look things up.</param>
/// <param name="Thinking">Of the output tokens, the ones spent reasoning; the reasoning itself is never kept.</param>
internal sealed record ProtonModelCall(string Stop, bool Tools, int Input, int CacheRead, int CacheWrite, int Output, int? Thinking, int Ms);

/// <summary>
/// One line in the server's log for each question: how it ran, which limits it met and why it ended. Names of tools,
/// counts, times and money only: never the question, the answer, a tool's input or data, or the model's reasoning. The
/// usage row's id ties it to the ledger for whoever may read that.
/// </summary>
internal static class ProtonRunLog
{
    public static string Of(ProtonTurn turn, ProtonExecutionBudget budget, ProtonUsage record, string effort, bool rolledOver)
    {
        var limits = budget.Limits;
        var calls = turn.ToolCalls;
        return ProtonJson.Serialize(new
        {
            usage_id = record.Id,
            conversation_id = record.ConversationId,
            channel = record.Channel,
            model = record.Model,
            effort,
            outcome = record.Outcome,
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
                calculations = budget.Calculations,
                calculations_limit = budget.MaxCalculations,
                lookups = budget.Lookups,
                lookups_limit = limits.ToolCalls,
                model_calls = turn.ModelCalls.Count,
                model_calls_limit = limits.ModelCalls,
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
            model_calls = turn.ModelCalls,
            // the last call's whole prompt, as billed: the size of the conversation the next question carries on
            context_tokens = turn.LastInputTokens,
            rolled_over = rolledOver,
            tokens = new { input = record.InputTokens, cache_read = record.CacheReadTokens, cache_write = record.CacheWriteTokens, output = record.OutputTokens },
            cost_usd = record.CostUsd,
            first_reply_ms = turn.FirstReplyMs,
            ms = turn.ElapsedMs,
        });
    }
}
