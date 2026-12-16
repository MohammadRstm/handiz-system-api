using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>
/// The service areas' tools (the public website, Talent, Lead Search and Social media) stand in for the endpoint whose
/// data they return, so a user is offered them exactly when the page would show it.
/// </summary>
public class ProtonServiceAreaToolsTests
{
    private static IProtonTool Tool(string name) => ProtonTestTools.All.Single(t => t.Name == name);

    [Theory]
    [InlineData("get_website_projects", nameof(WebsiteController.Projects))]
    // it declared the projects' endpoint until 14 December 2026
    [InlineData("get_website_content", nameof(WebsiteController.Content))]
    public void The_website_reads_stand_in_for_their_own_endpoints(string tool, string action)
        => ShouldStandFor(Tool(tool), ProtonEndpoint.Of<WebsiteController>(action));

    [Fact]
    public void Making_media_with_Higgsfield_is_a_strong_Social_card_that_never_runs_without_one()
    {
        var tool = Tool(ProposeSocialMediaMakeTool.ToolName);
        ShouldStandFor(tool, ProtonEndpoint.OfWrite<SocialGenerationsController>(nameof(SocialGenerationsController.Create)));
        (ProtonCoverage.TierOf(tool.Name), ProtonCoverage.FamilyOf(tool.Name)).ShouldBe((ProtonTier.Strong, ProtonFamily.Social));
        // it spends money: only on a turn in the user's own words, and always on a card
        ProtonCoverage.NeedsOwnWords(tool.Name).ShouldBeTrue();
        ProtonCoverage.MayRunWithoutCard(tool.Name).ShouldBeFalse();
    }

    [Fact]
    public void A_plan_run_makes_media_with_no_card_through_the_same_endpoint_in_the_same_family()
    {
        var tool = Tool(MakeSocialMediaTool.ToolName);
        ShouldStandFor(tool, ProtonEndpoint.OfWrite<SocialGenerationsController>(nameof(SocialGenerationsController.Create)));
        (tool as IProtonActionTool).ShouldNotBeNull().RunsAtOnce.ShouldBeTrue();
        (ProtonCoverage.TierOf(tool.Name), ProtonCoverage.FamilyOf(tool.Name)).ShouldBe((ProtonTier.Strong, ProtonFamily.Social));
        ProtonCoverage.SecondWays.ShouldContain(e => e.Tool == MakeSocialMediaTool.ToolName);
    }

    [Fact]
    public void The_make_card_tells_the_model_every_preset_Higgsfield_is_offered_with()
    {
        foreach (var kind in Enum.GetValues<SocialGenerationKind>())
        {
            foreach (var preset in SocialGenerationRules.PresetsOf(kind))
            {
                SocialMakeInput.PresetWords.ShouldContain(preset, customMessage: $"{kind}'s preset {preset} is missing from the card's description.");
            }
        }
    }

    private static void ShouldStandFor(IProtonTool tool, ProtonEndpoint endpoint)
    {
        tool.Endpoint.Name.ShouldBe(endpoint.Name, tool.Name);
        tool.Endpoint.Policies.ShouldBe(endpoint.Policies, ignoreOrder: true, tool.Name);
        tool.Endpoint.Writes.ShouldBe(endpoint.Writes, tool.Name);
    }
}
