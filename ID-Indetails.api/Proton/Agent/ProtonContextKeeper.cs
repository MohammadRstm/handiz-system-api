using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Models.Messages;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Prompts;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Services.Common.Abstraction;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// Keeps a chat's context the right size (docs/proton.md, "What a chat remembers"). Once an answer is out, it measures
/// the chat; past the limit, the model itself summarises the older questions, and the provider returns the summary as
/// one signed block that takes their place. The latest questions stay word for word, their reasoning with them. Nobody
/// waits for it: a question asked meanwhile goes on with the whole chat, and the next one takes the summary in.
/// </summary>
public sealed class ProtonContextKeeper(
    IAnthropicClient anthropic,
    IServiceScopeFactory scopes,
    IMemoryCache cache,
    IOptions<ProtonOptions> options,
    IHostApplicationLifetime lifetime,
    ILogger<ProtonContextKeeper> log)
{
    /// <summary>The provider's name for summaries it writes on request; a chat holding one needs it on every call.</summary>
    private const string SummaryFeature = "compact-2026-09-04";

    private const string SummaryBlock = "compaction";

    /// <summary>
    /// Room for the summary and the reasoning before it. One that is cut off is paid for and lost; much more than this and
    /// the SDK wants the call streamed.
    /// </summary>
    private const int SummaryMaxTokens = 20_000;

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(3);

    private static readonly TimeSpan OwnPartKept = TimeSpan.FromHours(4);

    /// <summary>The client for a chat's model calls: one that holds a summary must say so on each.</summary>
    public IAnthropicClient ClientFor(ProtonConversation conversation) => conversation.Summary is null ? anthropic : WithSummaries(anthropic);

    /// <summary>
    /// Looks after the chat once its answer is out. The chat is read here and now; the rest goes on in the background,
    /// and its result waits in <see cref="ProtonConversation.Upkeep"/> for the next question.
    /// </summary>
    /// <param name="last">The question's last model call: the same instructions, tools and settings keep the prompt cached and the kept reasoning valid.</param>
    /// <param name="contextTokens">The context after that call, when its usage tells; null when the provider worked inside it.</param>
    /// <param name="usageId">The question's usage row, which the summary's cost is added to.</param>
    public void LookAfter(ProtonConversation conversation, MessageCreateParams last, int? contextTokens, long usageId)
    {
        if (conversation.TakeUpkeep())
        {
            // a summary was ready before this answer was: the last call still had the questions it stands for
            contextTokens = null;
        }

        if (conversation.Upkeep is not null)
        {
            return;
        }

        var chat = conversation.Snapshot();
        var client = ClientFor(conversation);
        var (id, access) = (conversation.Id, conversation.AccessFingerprint);
        conversation.Upkeep = Task.Run(() => RunAsync(client, id, access, chat, last, contextTokens, usageId));
    }

    private async Task<ProtonUpkeep?> RunAsync(
        IAnthropicClient client, Guid conversationId, string access, ProtonChatSnapshot chat, MessageCreateParams last, int? contextTokens, long usageId)
    {
        var (settings, stopping) = (options.Value.Context, lifetime.ApplicationStopping);
        try
        {
            var context = contextTokens ?? await CountAsync(client, last, chat.Messages, stopping);
            var ownPart = await OwnPartAsync(client, last, access, stopping);
            var size = Math.Max(0, context - ownPart);
            using var scope = scopes.CreateScope();
            var usage = scope.ServiceProvider.GetRequiredService<ProtonUsageService>();
            var written = settings.Summaries && ProtonContextRules.IsLong(size, settings.MaxChatTokens)
                ? await SummariseAsync(client, scope.ServiceProvider.GetRequiredService<IClock>(), usage, conversationId, chat, last, size, stopping)
                : null;
            await usage.AddUpkeepAsync(usageId, written?.Tokens ?? ProtonTokens.None, new JsonObject
            {
                // with how it was measured: from the last call's usage, or counted by the provider
                ["context_tokens"] = context,
                ["counted"] = contextTokens is null,
                ["own_tokens"] = ownPart,
                ["chat_tokens"] = size,
                ["questions"] = chat.Lengths.Count,
                ["summary"] = written?.Diagnostics,
            }, stopping);
            return new ProtonUpkeep(size, written?.Summary);
        }
        catch when (stopping.IsCancellationRequested)
        {
            // the server is going down, and the chat in its memory with it
            return null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // the chat goes on whole; the next answer tries again
            log.LogWarning(exception, "Proton conversation {ConversationId} couldn't be looked after.", conversationId);
            return null;
        }
    }

    /// <summary>What asking for a summary came to: what it cost is owed even when none was written.</summary>
    private sealed record Written(ProtonSummary? Summary, ProtonTokens Tokens, JsonObject Diagnostics);

    /// <summary>Null when it couldn't be asked for: the provider failed, or the month's budget is used.</summary>
    private async Task<Written?> SummariseAsync(
        IAnthropicClient client, IClock clock, ProtonUsageService usage, Guid conversationId, ProtonChatSnapshot chat, MessageCreateParams last, int size,
        CancellationToken stopping)
    {
        var kept = ProtonContextRules.QuestionsToKeep(size, chat.Lengths, options.Value.Context.MaxChatTokens);
        var questions = chat.Lengths.Count - kept;
        var watch = Stopwatch.StartNew();
        try
        {
            // held like a question's own, so a summary never spends past the month's budget either
            using var hold = await usage.HoldBudgetAsync(stopping);
            // never asked twice in a row, as the first may have been billed: the next answer tries again
            var response = await WithSummaries(client).WithOptions(o => o with { Timeout = Patience, MaxRetries = 0 })
                .Messages.Create(SummaryRequest(last, chat.UpTo(questions)), stopping);
            var block = response.Content.Select(b => b.Json).FirstOrDefault(b => b.GetProperty("type").ValueEquals(SummaryBlock));
            var summary = block.ValueKind == JsonValueKind.Object ? new ProtonSummary(new ContentBlockParam(block), questions, clock.UtcNow) : null;
            var tokens = TokensOf(response.Usage);
            log.LogInformation(
                "Proton conversation {ConversationId}, {ChatTokens} tokens long: a summary of its first {Questions} questions {Result} in {Ms} ms.",
                conversationId, size, questions, summary is null ? "didn't come" : "was written", watch.ElapsedMilliseconds);
            return new Written(summary, tokens, new JsonObject
            {
                ["written"] = summary is not null,
                ["stop"] = summary is null ? response.StopReason?.Raw() : null,
                ["questions"] = questions,
                ["kept"] = kept,
                ["input"] = tokens.Input,
                ["cache_read"] = tokens.CacheRead,
                ["cache_write"] = tokens.CacheWrite,
                ["output"] = tokens.Output,
                ["cost_usd"] = ProtonUsageRules.CostOf(tokens, usage.Prices),
                ["ms"] = watch.ElapsedMilliseconds,
            });
        }
        catch (Exception exception) when (exception is not OutOfMemoryException && !stopping.IsCancellationRequested)
        {
            log.LogWarning(exception, "Proton conversation {ConversationId} couldn't be summarised.", conversationId);
            return null;
        }
    }

    private static MessageCreateParams SummaryRequest(MessageCreateParams last, IReadOnlyList<MessageParam> messages)
    {
        var request = last with { Messages = messages.ToList(), MaxTokens = SummaryMaxTokens, ToolChoice = new ToolChoiceAuto() };
        var body = new Dictionary<string, JsonElement>(request.RawBodyData)
        {
            // this version of the SDK has the parameter only among its beta types
            [SummaryBlock] = JsonSerializer.SerializeToElement(new { type = "summarize", instructions = ProtonPrompts.Summary }),
        };
        return MessageCreateParams.FromRawUnchecked(request.RawHeaderData, request.RawQueryData, body);
    }

    /// <summary>
    /// What comes with every question whatever the chat: Proton's instructions and the tools offered under this access.
    /// The same for everyone with that access, so it is counted once and remembered.
    /// </summary>
    private async Task<int> OwnPartAsync(IAnthropicClient client, MessageCreateParams last, string access, CancellationToken cancellationToken)
    {
        var key = $"proton:own-part:{ProtonPrompts.ChatVersion}:{ProtonHistoryRules.AccessKey(access)}";
        if (cache.TryGetValue(key, out int known))
        {
            return known;
        }

        var tokens = await CountAsync(client, last, [new MessageParam { Role = Role.User, Content = "." }], cancellationToken);
        cache.Set(key, tokens, OwnPartKept);
        return tokens;
    }

    /// <summary>
    /// The context these messages make with the request's instructions and tools, counted by the provider (free). A call's
    /// usage says the same, except when the provider searched or read inside the call: it then bills the context again for
    /// every step, and the total says what was paid, not how long the chat is.
    /// </summary>
    private static async Task<int> CountAsync(
        IAnthropicClient client, MessageCreateParams last, IReadOnlyList<MessageParam> messages, CancellationToken cancellationToken)
    {
        var body = (last with { Messages = messages.ToList() }).RawBodyData
            .Where(p => p.Key is "model" or "system" or "tools" or "thinking" or "messages")
            .ToDictionary(p => p.Key, p => p.Value);
        var count = await client.Messages.CountTokens(
            MessageCountTokensParams.FromRawUnchecked(last.RawHeaderData, last.RawQueryData, body), cancellationToken);
        return (int)count.InputTokens;
    }

    /// <summary>A summary is billed as a step of its own; the usage's own totals leave it out.</summary>
    private static ProtonTokens TokensOf(Anthropic.Models.Messages.Usage usage)
    {
        var tokens = ProtonTokens.None;
        if (usage.RawData.TryGetValue("iterations", out var steps) && steps.ValueKind == JsonValueKind.Array)
        {
            foreach (var step in steps.EnumerateArray())
            {
                int Count(string name) => step.TryGetProperty(name, out var value) && value.TryGetInt32(out var count) ? count : 0;
                tokens = tokens.Add(new ProtonTokens(
                    Count("input_tokens"), Count("output_tokens"), Count("cache_read_input_tokens"), Count("cache_creation_input_tokens")));
            }
        }

        return tokens;
    }

    private static IAnthropicClient WithSummaries(IAnthropicClient client)
        => client.WithOptions(o => o with { ExtraHeaders = new Dictionary<string, string> { ["anthropic-beta"] = SummaryFeature } });
}
