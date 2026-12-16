using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Request.Requirements;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>
/// The card that puts a change made through Proton back (roadmap item 9): the same tool the other way, worked out from
/// what was confirmed, in the same input the model would give. A change with no clean way back has none.
/// </summary>
public class ProtonUndoTests
{
    private static JsonObject? UndoOf(string tool, object args)
        => ProtonTestTools.All.OfType<IProtonActionTool>().Single(t => t.Name == tool)
            .UndoInput(JsonSerializer.SerializeToElement(args, ProtonJson.Options));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_ticked_requirement_is_reopened_and_a_reopened_one_ticked(bool done, bool back)
    {
        var undo = UndoOf("propose_set_requirement_done", new RequirementDoneArgs(7, 42, done))!;

        (undo["project_id"]!.GetValue<long>(), undo["requirement_id"]!.GetValue<long>(), undo["done"]!.GetValue<bool>()).ShouldBe((7, 42, back));
    }

    [Fact]
    public void An_edited_requirement_goes_back_to_its_text_deadline_and_people()
    {
        var before = new SaveRequirementRequest { Text = "Facade drawings", Deadline = new DateOnly(2026, 12, 20), AssigneeIds = [4, 5] };
        var after = new SaveRequirementRequest { Text = "Facade and roof drawings", Deadline = null, AssigneeIds = [4] };

        var undo = UndoOf("propose_update_requirement", new RequirementArgs(7, 42, after, before))!;

        undo["text"]!.GetValue<string>().ShouldBe("Facade drawings");
        undo["deadline"]!.GetValue<string>().ShouldBe("2026-12-20");
        undo["clear_deadline"]!.GetValue<bool>().ShouldBeFalse();
        undo["assignee_ids"]!.AsArray().Select(n => n!.GetValue<long>()).ShouldBe([4L, 5L]);
    }

    [Fact]
    public void A_requirement_that_had_no_deadline_loses_the_one_it_was_given()
    {
        var before = new SaveRequirementRequest { Text = "Site survey" };
        var after = before with { Deadline = new DateOnly(2026, 12, 20) };

        UndoOf("propose_update_requirement", new RequirementArgs(7, 42, after, before))!["clear_deadline"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Theory]
    [InlineData(ProjectStatusRules.Action.Hold, "resume")]
    [InlineData(ProjectStatusRules.Action.Resume, "hold")]
    public void A_project_put_on_hold_is_resumed_and_a_resumed_one_put_back_on_hold(ProjectStatusRules.Action action, string back)
        => UndoOf("propose_change_project_status", new ProjectStatusArgs(9, action))!["change"]!.GetValue<string>().ShouldBe(back);

    [Fact]
    public void Progress_goes_back_to_what_it_was_by_hand_or_to_following_the_requirements()
    {
        var byHand = UndoOf("propose_project_progress", new ProjectProgressArgs(9, 40, true, new SetProjectProgressRequest { ProgressPct = 60 }))!;
        (byHand["progress_pct"]!.GetValue<int>(), byHand["automatic"]!.GetValue<bool>()).ShouldBe((40, false));

        var automatic = UndoOf("propose_project_progress", new ProjectProgressArgs(9, 25, false, new SetProjectProgressRequest { ProgressPct = 60 }))!;
        automatic["automatic"]!.GetValue<bool>().ShouldBeTrue();
        automatic["progress_pct"].ShouldBeNull();
    }

    [Fact]
    public void A_change_with_no_clean_way_back_has_no_card_to_undo_it()
    {
        // an added requirement is removed by hand; completing a project is undone by reopening it, a decision of its own
        UndoOf("propose_add_requirement", new RequirementArgs(7, null, new SaveRequirementRequest { Text = "New" }, null)).ShouldBeNull();
        UndoOf("propose_change_project_status", new ProjectStatusArgs(9, ProjectStatusRules.Action.Complete)).ShouldBeNull();
    }
}
