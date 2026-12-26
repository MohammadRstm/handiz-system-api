using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// One question asked to Proton and what it cost: the usage ledger behind the monthly budget, and the stored
/// transcript of the turn (question, answer, and which tools ran with which parameters — never the tool results).
/// </summary>
public class ProtonUsage
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public Guid ConversationId { get; set; }

    public DateTime OccurredAt { get; set; }

    public string Model { get; set; } = string.Empty;

    public string PromptVersion { get; set; } = string.Empty;

    public ProtonOutcome Outcome { get; set; }

    /// <summary>Typed or spoken. A spoken question is a row of its own model; the voice session around it is another row.</summary>
    public ProtonChannel Channel { get; set; } = ProtonChannel.Text;

    /// <summary>Only on the row of a voice session or a voice note: how long it was, as the provider reported it (or as estimated, see Outcome).</summary>
    public int? VoiceSeconds { get; set; }

    public int RoundTrips { get; set; }

    public int ToolCalls { get; set; }

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public int CacheReadTokens { get; set; }

    public int CacheWriteTokens { get; set; }

    /// <summary>Estimated provider cost in USD, from the configured prices.</summary>
    public decimal CostUsd { get; set; }

    public string Question { get; set; } = string.Empty;

    public string? Answer { get; set; }

    /// <summary>JSON list of the tool calls: name, parameters with free text replaced by its length, status, duration.</summary>
    public string Tools { get; set; } = "[]";

    /// <summary>
    /// JSON: how the question ran, for finding out why one ended as it did. Which limits it met, each model call's
    /// tokens and time, and each tool's name, status and time. Never the question, the answer, a tool's input or data,
    /// or the model's reasoning. Null on rows that aren't an asked question, and on those from before it was kept.
    /// </summary>
    public string? Diagnostics { get; set; }

    public User User { get; set; } = null!;
}
