using ID_Indetails.api.Business.Proton;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// What the app tells the model while it answers. The first two go into the conversation as system messages of their
/// own, after the tool results: words put beside tool results teach the model to end its turn there, which is one way
/// an answer comes back empty. They are only ever added, never changed, so its earlier reasoning stays valid.
/// </summary>
internal static class ProtonNotices
{
    /// <summary>No more lookups: the model writes the answer from what it has.</summary>
    public const string LookupsAreOver =
        "Lookups are over for this question: no more tools can run, and the user hasn't been given an answer yet. Write that " +
        "answer now, as text, from what the tools have already returned. Start with what the data shows, with its names and " +
        "figures. Then say plainly which parts of the question you couldn't check or finish. Call anything you haven't " +
        "confirmed a possibility, not a fact, and don't promise to look further in this answer.";

    /// <summary>The last reply had no text.</summary>
    public static string NothingWritten(bool found) => found
        ? "Your last reply had no text in it, so the user saw nothing. No more tools can run for this question. Write the answer " +
          "to it now, as text, from what the tools have already returned, and say plainly what you couldn't check. Call anything " +
          "you haven't confirmed a possibility, not a fact."
        : "Your last reply had no text in it, so the user saw nothing. Answer their question now: look things up first if you " +
          "need to, then write the answer as text.";

    /// <summary>The result of a lookup that isn't run because the question is at a limit.</summary>
    public static string Refused(ProtonStop limit) => limit == ProtonStop.Time
        ? """{"status":"refused","message":"The time for lookups is over for this question: answer with what you have, and say what you couldn't check."}"""
        : """{"status":"refused","message":"Tool limit reached for this question: answer with what you have, and say what you couldn't check."}""";
}

/// <summary>How long a streamed model call may go without writing: before its first words, and between them.</summary>
internal sealed record ProtonSilence(TimeSpan BeforeWriting, TimeSpan WhileWriting);
