using System.Text.Json;
using Anthropic.Models.Messages;
using ID_Indetails.api.Proton.Agent;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonTranscriptTests
{
    private static MessageParam Of(Role role, params ContentBlockParam[] blocks) => new() { Role = role, Content = blocks.ToList() };

    private static ContentBlockParam Said(string text) => new TextBlockParam { Text = text };

    [Fact]
    public void The_transcript_holds_what_was_asked_and_looked_up_and_never_the_reasoning()
    {
        var transcript = ProtonTranscript.Write(
        [
            Of(Role.User, Said("Who owes us most?")),
            Of(Role.Assistant,
                new ThinkingBlockParam { Thinking = "Perhaps the invoices.", Signature = "sig" },
                new ToolUseBlockParam { ID = "toolu_1", Name = "list_invoices", Input = new Dictionary<string, JsonElement> { ["overdue"] = JsonSerializer.SerializeToElement(true) } }),
            Of(Role.User, new ToolResultBlockParam { ToolUseID = "toolu_1", Content = """{"balance":96000}""" }),
            Of(Role.System, Said("Your lookups are over.")),
            Of(Role.Assistant, Said("Atlas does.")),
        ]);

        transcript.ShouldBe("""
            USER: Who owes us most?
            LOOKUP list_invoices {"overdue":true}
            RESULT of list_invoices: {"balance":96000}
            ASSISTANT: Atlas does.
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_long_chat_keeps_its_latest_part()
    {
        var messages = Enumerable.Range(1, 5).Select(i => Of(Role.User, Said($"{i}{new string('x', ProtonTranscript.MaxLength / 3)}"))).ToList();

        var transcript = ProtonTranscript.Write(messages);

        transcript.ShouldStartWith("(An earlier part of the chat is left out.)\nUSER: 4");
        transcript.ShouldContain("USER: 5");
        transcript.Length.ShouldBeLessThan(ProtonTranscript.MaxLength + 100);
    }
}
