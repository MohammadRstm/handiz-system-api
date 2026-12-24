namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// How much of a chat the model is sent word for word (docs/proton.md, "What a chat remembers"). Only the chat's own
/// messages count: Proton's instructions and tools come with every question whatever the chat, so a limit on the whole
/// request would leave less room for the chat each time they grow.
/// </summary>
public static class ProtonContextRules
{
    /// <summary>The latest questions may keep up to this share of the limit word for word when the rest is summarised.</summary>
    private const int KeptShare = 4;

    /// <summary>A chat whose summary never came may grow to this many times the limit before it starts afresh.</summary>
    private const int StartAfreshAt = 3;

    /// <summary>The older part is summarised once the chat is longer than this.</summary>
    public static bool IsLong(int chatTokens, int limit) => chatTokens > limit;

    /// <summary>
    /// The chat can only carry on from a recap of its questions and answers: summaries are switched off, or the provider
    /// has failed to write one while the chat went on growing.
    /// </summary>
    public static bool MustStartAfresh(int chatTokens, int limit, bool summaries)
        => chatTokens > (summaries ? (long)limit * StartAfreshAt : limit);

    /// <summary>
    /// How many of the latest questions stay word for word: as many as fit their share of the limit, and never all of
    /// them, or there would be nothing to summarise. None, when the last one alone is too long.
    /// </summary>
    /// <param name="chatTokens">The chat's size as measured.</param>
    /// <param name="lengths">How long each question's messages are, oldest first, in any unit: they share out the size.</param>
    public static int QuestionsToKeep(int chatTokens, IReadOnlyList<int> lengths, int limit)
    {
        var whole = Math.Max(1L, lengths.Sum(l => (long)l));
        var kept = 0;
        for (var length = 0L; kept < lengths.Count - 1; kept++)
        {
            length += lengths[^(kept + 1)];
            if (length * chatTokens / whole > limit / KeptShare)
            {
                break;
            }
        }

        return kept;
    }
}
