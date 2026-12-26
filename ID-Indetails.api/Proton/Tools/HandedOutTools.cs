using System.ComponentModel;
using ID_Indetails.api.Business.Requirements;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Requirements;
using ID_Indetails.api.DTO.Response.Requirements;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Requirements.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record HandedOutInput
{
    [Description("design or execution; leave out for every business the user sees.")]
    public ProtonDomain? Domain { get; init; }

    [Description($"Done work from the last this many days (1 to 90, 14 by default): for \"what got done this week\", 7.")]
    public int? Days { get; init; }
}

/// <summary>The work the user handed out as GET /api/me/handed-out returns it, with how to read it.</summary>
public sealed record HandedOutWork(HandedOutResponse Work, string Note);

/// <summary>
/// The work the user handed out (roadmap item 8): the requirements they added and assigned to others, where each
/// stands, and what was done lately, so Proton can report back without opening every project.
/// </summary>
public sealed class ReadHandedOutWorkTool(IRequirementService requirements) : ProtonReadTool<HandedOutInput>
{
    public override string Name => "read_handed_out_work";

    public override string Description =>
        "The work the user handed out: the requirements they added on projects and assigned to other people, across every " +
        "project they see. Each with who has it, its deadline and where it stands (overdue, due_soon, open or done, with who " +
        "ticked it and when), late first; done ones only from the last days. Use it for \"what did I hand out\", \"what's " +
        "late from what I asked for\", \"did Sarah finish the facade drawings\", \"what got done this week\", and to report " +
        "back on work the user gave out. Only the user's own: never what someone else handed out. To be shown the page " +
        "(\"show me the work I handed out\"), open_page handed_out instead.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<MyWorkController>(nameof(MyWorkController.HandedOut));

    protected override ProtonShown ShownOf(HandedOutInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.PerBusiness(input.Domain, output, context, d => ProtonResultPlace.OnPage(ProtonPage.HandedOut, d))
            .NearWhen(input.Days is not null, "the page has what was done in its own last days");

    protected override async Task<ProtonToolOutput> RunAsync(HandedOutInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new HandedOutQuery { Domain = input.Domain?.Code(), Days = input.Days ?? HandedOut.DefaultDays };
        await context.ValidateAsync(query, cancellationToken);
        var work = await requirements.HandedOutAsync(query, cancellationToken);
        var refs = work.Items
            .DistinctBy(i => i.Project.Id)
            .Select(i => new ProtonRef(ProtonRefType.Project, i.Project.Id, i.Project.Title, i.Domain))
            .ToList();

        return new ProtonToolOutput(
            new HandedOutWork(work,
                $"Only requirements the user added and assigned to someone else. Late first: say who has each and how late " +
                $"(days_left below 0). due_soon is within {HandedOut.SoonDays} days. Done ones are from the last {work.Days} days, " +
                "with who ticked them. A requirement the user gave out by message, not on a project, isn't here: look at your " +
                "follow-ups for it. Offer to nudge the person (a message card) or to move a deadline (a requirement card); change nothing unasked."),
            refs);
    }
}
