using Anthropic;
using Anthropic.Models.Messages;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Proton.Prompts;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>What a second look came to, for the run log: counts, time and money, never the words.</summary>
/// <param name="Doubted">Statements the everyday model called wrong.</param>
/// <param name="Corrected">Of those, the ones the analysis model agreed on and the app could correct.</param>
/// <param name="Failed">A call didn't come back, so the answer stands as it was written.</param>
internal sealed record ProtonLook(int Doubted, int Corrected, bool Failed, decimal CostUsd, int Ms);

/// <summary>
/// Reads an analytical answer once more against its own lookups before it is final (docs/proton.md, "The second look").
/// The everyday model says which statements the lookups contradict; only when there are any does the model that wrote the
/// answer rule on them, and the app makes the corrections it agrees with. Nothing is looked up or changed on the way,
/// and whatever fails, the answer stands as it was written.
/// </summary>
/// <param name="count">Adds a call's cost to the question's.</param>
internal sealed class ProtonSecondLook(IAnthropicClient client, ProtonModelSetting checker, ProtonModelSetting author, Action<Message, ProtonModelSetting> count)
{
    /// <summary>The reasoning counts too; what is written back is a few lines.</summary>
    private const int MaxTokens = 6_000;

    /// <summary>The author only says which words to change: that takes little thought once they are pointed out.</summary>
    private const string RulingEffort = "low";

    /// <summary>Statements the first call doubted, set as soon as it is back.</summary>
    public int Doubted { get; private set; }

    /// <param name="messages">The chat with this question's lookups; the answer itself comes apart.</param>
    /// <param name="given">Everything the answer could rest on.</param>
    public async Task<(string Answer, IReadOnlyList<ProtonCorrection> Made)> AtAsync(
        string answer, IReadOnlyList<MessageParam> messages, IReadOnlyCollection<string> given, CancellationToken cancellationToken)
    {
        var transcript = $"<transcript>\n{ProtonTranscript.Write(messages)}\n</transcript>\n\n<answer>\n{answer}\n</answer>";
        var doubts = ProtonSecondLookRules.DoubtsIn(await AskAsync(checker, checker.Effort, ProtonPrompts.SecondLook, transcript, cancellationToken));
        Doubted = doubts.Count;
        if (doubts.Count == 0)
        {
            return (answer, []);
        }

        var ruling = await AskAsync(author, RulingEffort, ProtonPrompts.SecondLookRuling, $"{transcript}\n\n<flagged>\n{ProtonJson.Serialize(doubts)}\n</flagged>", cancellationToken);
        return ProtonSecondLookRules.Correct(answer, ruling, given);
    }

    private async Task<string> AskAsync(ProtonModelSetting by, string effort, string instructions, string text, CancellationToken cancellationToken)
    {
        // asked once: a second try would keep the user waiting for an answer they can already read
        var response = await client.WithOptions(o => o with { MaxRetries = 0 }).Messages.Create(
            new MessageCreateParams
            {
                Model = by.Model,
                MaxTokens = MaxTokens,
                System = instructions,
                Messages = [new MessageParam { Role = Role.User, Content = text }],
                Thinking = new ThinkingConfigAdaptive(),
                OutputConfig = new OutputConfig { Effort = Enum.Parse<Effort>(effort, ignoreCase: true) },
            },
            cancellationToken);
        count(response, by);
        return string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : null));
    }
}
