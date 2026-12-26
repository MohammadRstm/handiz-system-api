using ID_Indetails.api.Proton.Agent;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>What the chat calls the tools Proton used: words a person reads, never a tool's code name.</summary>
public class ProtonToolNamesTests
{
    [Theory]
    [InlineData("list_projects", "Projects")]
    [InlineData("list_work_entries", "Work entries")]
    [InlineData("get_boq", "BOQ")]
    [InlineData("list_design_vos", "Design VOs")]
    [InlineData("compare_money", "Figures compared")]
    [InlineData("web_search", "Web search")]
    [InlineData("a_tool_added_later", "A tool added later")]
    public void A_tool_is_named_in_plain_words(string tool, string name) => ProtonToolNames.Of(tool).ShouldBe(name);

    /// <summary>"Send invoice" would read as sent; nothing is until the card gets its yes.</summary>
    [Fact]
    public void A_proposed_change_is_named_as_its_card()
        => ProtonToolNames.Of("propose_send_invoice").ShouldBe("Card: send invoice");

    [Theory]
    [InlineData("suggest_replies")]
    [InlineData("offer_choices")]
    [InlineData("show_evidence")]
    public void Buttons_under_the_answer_are_not_shown_as_tools(string tool) => ProtonToolNames.Of(tool).ShouldBeNull();

    [Fact]
    public void Every_tool_has_a_name_short_enough_for_the_chat_and_a_status_phrase()
    {
        foreach (var tool in ProtonTestTools.All.Select(t => t.Name))
        {
            if (ProtonToolNames.Of(tool) is { } name)
            {
                name.ShouldNotContain("_", Case.Sensitive, tool);
                char.IsUpper(name[0]).ShouldBeTrue(tool);
                name.Length.ShouldBeLessThanOrEqualTo(45, tool);
            }

            ProtonStatus.Of(tool).ShouldEndWith("…", Case.Sensitive, tool);
            ProtonStatus.Of(tool).ShouldNotContain("_", Case.Sensitive, tool);
        }
    }

    [Theory]
    [InlineData("list_projects", "Going through the projects…")]
    [InlineData("list_invoices", "Checking: Invoices…")]
    [InlineData("propose_send_invoice", "Preparing the change…")]
    [InlineData("web_search", "Searching the web…")]
    public void The_status_says_what_is_being_done(string tool, string phrase) => ProtonStatus.Of(tool).ShouldBe(phrase);
}
