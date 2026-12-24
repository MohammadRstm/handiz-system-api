using System.Text.Json;
using Anthropic.Models.Messages;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Tools;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonConversationTests
{
    private static readonly DateTime At = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static readonly ContentBlockParam Block =
        new(JsonDocument.Parse("""{"type":"compaction","content":"Notes.","encrypted_content":"signed"}""").RootElement);

    private static ProtonConversation New() => new(Guid.NewGuid(), 7, "access");

    /// <summary>A question of two messages.</summary>
    private static List<MessageParam> Question(int n, string? answer = null)
        => [new() { Role = Role.User, Content = $"Question {n}" }, new() { Role = Role.Assistant, Content = answer ?? $"Answer {n}" }];

    private static ProtonConversation With(int questions)
    {
        var conversation = New();
        for (var n = 1; n <= questions; n++)
        {
            conversation.Add(Question(n));
            conversation.RememberExchange(new ProtonPastExchange($"Question {n}", $"Answer {n}", At, []));
        }

        return conversation;
    }

    private static Task<ProtonUpkeep?> Done(int tokens, int? summarised = null)
        => Task.FromResult<ProtonUpkeep?>(new ProtonUpkeep(tokens, summarised is { } n ? new ProtonSummary(Block, n, At) : null));

    private static List<string> Texts(ProtonConversation conversation)
        => conversation.Messages.Select(m => m.RawData["content"]).Select(c => c.ValueKind == JsonValueKind.String ? c.GetString()! : c[0].GetProperty("type").GetString()!).ToList();

    [Fact]
    public void A_summary_takes_the_place_of_the_questions_it_covers_and_the_later_ones_stay_word_for_word()
    {
        var conversation = With(3);
        var alpha = new ProtonRef(ProtonRefType.Project, 4, "Alpha", "design");
        conversation.Known[(alpha.Type, alpha.Id)] = alpha;
        conversation.Upkeep = Done(30_000, summarised: 2);
        // asked while the summary was being written
        conversation.Add(Question(4));

        conversation.TakeUpkeep().ShouldBeTrue();

        Texts(conversation).ShouldBe(["compaction", "Question 3", "Answer 3", "Question 4", "Answer 4"]);
        conversation.Messages[0].Role.Raw().ShouldBe("assistant");
        conversation.Summary.ShouldNotBeNull().At.ShouldBe(At);
        conversation.SummarisedQuestions.ShouldBe(2);
        conversation.ChatTokens.ShouldBe(0);
        conversation.Known.ShouldContainKey((ProtonRefType.Project, 4L));
        // nothing is lost to a recap
        conversation.Past.ShouldBeEmpty();
        conversation.TakeUpkeep().ShouldBeFalse();
    }

    [Fact]
    public void A_later_summary_covers_the_earlier_one()
    {
        var conversation = With(3);
        conversation.Upkeep = Done(30_000, summarised: 2);
        conversation.TakeUpkeep();
        conversation.Add(Question(4));

        // what the next summary is written from: the first one, then the questions since
        var chat = conversation.Snapshot();
        chat.Lengths.Count.ShouldBe(2);
        chat.UpTo(1).Count.ShouldBe(3);
        chat.UpTo(2).Count.ShouldBe(5);

        conversation.Upkeep = Done(30_000, summarised: 2);
        conversation.TakeUpkeep().ShouldBeTrue();
        Texts(conversation).ShouldBe(["compaction"]);
        conversation.SummarisedQuestions.ShouldBe(4);
    }

    [Fact]
    public void Work_that_still_runs_failed_or_found_a_short_chat_leaves_the_messages_alone()
    {
        var conversation = With(2);
        var running = new TaskCompletionSource<ProtonUpkeep?>();
        conversation.Upkeep = running.Task;
        conversation.TakeUpkeep().ShouldBeFalse();
        conversation.Upkeep.ShouldNotBeNull();

        conversation.Upkeep = Task.FromException<ProtonUpkeep?>(new InvalidOperationException());
        conversation.TakeUpkeep().ShouldBeFalse();
        conversation.Upkeep.ShouldBeNull();

        conversation.Upkeep = Done(9_000);
        conversation.TakeUpkeep().ShouldBeFalse();
        conversation.ChatTokens.ShouldBe(9_000);
        conversation.Messages.Count.ShouldBe(4);
    }

    [Fact]
    public void A_picture_counts_for_little_when_the_questions_are_measured_against_each_other()
    {
        var conversation = New();
        conversation.Add(Question(1, new string('a', 3_000_000)));
        conversation.Add(Question(2, new string('b', 10_000)));

        var lengths = conversation.Snapshot().Lengths;

        lengths[0].ShouldBeLessThan(25_000);
        lengths[1].ShouldBeGreaterThan(9_999);
    }

    [Fact]
    public void Starting_afresh_keeps_the_id_and_what_the_tools_found_and_recaps_until_a_question_is_answered()
    {
        var conversation = With(4);
        var alpha = new ProtonRef(ProtonRefType.Project, 4, "Alpha", "design");
        conversation.Known[(alpha.Type, alpha.Id)] = alpha;
        // still being written: it is about messages that are gone, so it must not come back
        conversation.Upkeep = Done(90_000, summarised: 3);

        conversation.StartAfresh();

        conversation.Messages.ShouldBeEmpty();
        conversation.ChatTokens.ShouldBe(0);
        conversation.TakeUpkeep().ShouldBeFalse();
        conversation.Known.ShouldContainKey((ProtonRefType.Project, 4L));
        conversation.Past.Select(e => e.Question).ShouldBe(["Question 1", "Question 2", "Question 3", "Question 4"]);

        // once a question after it is answered, the recap is in the messages and isn't sent again
        conversation.RememberExchange(new ProtonPastExchange("Question 5", "Answer 5", At, []));
        conversation.Past.ShouldBeEmpty();
        // a chat that must start afresh again still knows what came before
        conversation.StartAfresh();
        conversation.Past.Count.ShouldBe(5);
    }

    [Fact]
    public void A_voice_session_starts_from_the_last_three_exchanges_kept_short()
    {
        var conversation = With(3);
        conversation.RememberExchange(new ProtonPastExchange(new string('q', 1_000), new string('a', 1_000), At, []));

        conversation.Exchanges.Select(e => e.Question.Length).ShouldBe([10, 10, 401]);
        conversation.Exchanges[2].Answer.Length.ShouldBe(401);
    }

    [Fact]
    public void A_chat_with_nothing_said_has_nothing_to_recap()
    {
        var conversation = New();
        conversation.StartAfresh();
        conversation.Past.ShouldBeEmpty();
    }
}
