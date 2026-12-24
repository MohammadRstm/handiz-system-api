using ID_Indetails.api.Business.Proton;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// What the app tells the model while it answers. All but the refusals go into the conversation as system messages of their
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

    /// <summary>No more lookups, but the figures already read can still be added up, divided and compared exactly.</summary>
    public const string OnlySumsLeft =
        "That was the last lookup for this question: nothing more can be read. You can still work figures out from what the " +
        "tools have already returned, with calculate and add_up. Do that if the answer needs it, then write the answer as text: " +
        "start with what the data shows, with its names and figures, and say plainly which parts of the question you couldn't " +
        "check or finish. Call anything you haven't confirmed a possibility, not a fact.";

    /// <summary>The last reply had no text.</summary>
    public static string NothingWritten(bool found) => found
        ? "Your last reply had no text in it, so the user saw nothing. No more tools can run for this question. Write the answer " +
          "to it now, as text, from what the tools have already returned, and say plainly what you couldn't check. Call anything " +
          "you haven't confirmed a possibility, not a fact."
        : "Your last reply had no text in it, so the user saw nothing. Answer their question now: look things up first if you " +
          "need to, then write the answer as text.";

    /// <summary>The result of a lookup or a sum that isn't run because the question is at a limit.</summary>
    public static string Refused(ProtonStop limit) => limit switch
    {
        ProtonStop.Time => """{"status":"refused","message":"The time for lookups is over for this question: answer with what you have, and say what you couldn't check."}""",
        ProtonStop.Calculations => """{"status":"refused","message":"This question has had all its calculations: answer with the figures you have, and say what you didn't work out."}""",
        _ => """{"status":"refused","message":"Tool limit reached for this question: answer with what you have, and say what you couldn't check."}""",
    };
}

/// <summary>How long a streamed model call may go without writing: before its first words, and between them.</summary>
internal sealed record ProtonSilence(TimeSpan BeforeWriting, TimeSpan WhileWriting);
