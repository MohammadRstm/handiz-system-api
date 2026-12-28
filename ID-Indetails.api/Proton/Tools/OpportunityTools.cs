using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.DTO.Response.Opportunities;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Opportunities.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record OpportunitiesInput
{
    [Description("One opportunity's id: its row then holds who introduced it, the contact's name, the client it became and its history.")]
    public long? OpportunityId { get; init; }

    [Description("Only at this stage: research, contacted, meeting, proposal, won or lost. Won and lost ones are left out unless this or closed asks for them.")]
    public OpportunityStage? Stage { get; init; }

    [Description("Only found this way: lead_search, enquiry (the website's contact form), lead_ad, referral, past_client, partner, event or other.")]
    public OpportunitySource? Source { get; init; }

    [Description("Only this person's: their id, from find or an earlier answer.")]
    public long? OwnerId { get; init; }

    [Description("Only open ones whose next step's day has passed.")]
    public bool? Late { get; init; }

    [Description("Only open ones with no next step.")]
    public bool? WithoutNextStep { get; init; }

    [Description("Only the closed ones: won and lost.")]
    public bool? Closed { get; init; }

    [Description("Words of its name, company, city or who introduced it.")]
    public string? Search { get; init; }
}

public sealed record OpportunityRow(
    long Id, string Name, string Company, string? Service, string? Market, string? City, string Source, string Stage, string Since,
    long OwnerId, string Owner, string? NextStep, DateOnly? NextStepBy, bool Late, string? LostBecause);

/// <param name="Count">How many match; the rows stop at 50.</param>
/// <param name="ThisMonth">How many opportunities reached each stage since the 1st, each counted once a stage.</param>
public sealed record OpportunityList(
    int Count, IReadOnlyList<OpportunityRow> Opportunities, OpportunityStageCountsResponse OpenByStage, int LateNow, int WithoutNextStepNow,
    OpportunityStageCountsResponse ThisMonth);

/// <param name="ContactDetails">Which of the contact's details are on file; never the details themselves.</param>
public sealed record OpportunityContactOnFile(string? Name, string? Role, string ContactDetails);

public sealed record OpportunityHistoryRow(string At, string By, string What, string? Text);

/// <param name="Client">The client it became: named only for someone who may see that client.</param>
/// <param name="SameCompany">Other open opportunities for the same company.</param>
/// <param name="History">Newest first, at most 30.</param>
public sealed record OpportunityDetail(
    OpportunityRow Opportunity, string? IntroducedBy, OpportunityContactOnFile? Contact, string? Client, IReadOnlyList<string> SameCompany,
    IReadOnlyList<OpportunityHistoryRow> History);

/// <summary>
/// The opportunity board, as its page shows it. A contact's email and phone are never read: only their name, their role
/// and whether the details are there.
/// </summary>
public sealed class GetOpportunitiesTool(IOpportunityService opportunities, IClock clock) : ProtonReadTool<OpportunitiesInput>
{
    private const int Max = 50;
    private const int MaxHistory = 30;

    public override string Name => "get_opportunities";

    public override string Description =>
        "The opportunity board (the Leads area): the work the company is trying to win, each with its company, stage (research, " +
        "contacted, meeting, proposal, won, lost), owner and next step, the soonest next step first, and the board's figures: open by " +
        "stage, late, without a next step, and how many reached each stage this month. With opportunity_id, one in full with its history. " +
        "Not the leads Lead Search found (get_leads) and not quotes: it holds no money.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<OpportunitiesController>(nameof(OpportunitiesController.List));

    public override string? OnlyInDomain => DomainCodes.Leads;

    protected override ProtonShown ShownOf(OpportunitiesInput input, ProtonToolOutput output, ProtonToolContext context)
        => input.OpportunityId is { } id
            ? ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Opportunity, id))
            : ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.Opportunities)).NearWhen(
                input is not
                {
                    Stage: null, Source: null, OwnerId: null, Late: null or false, WithoutNextStep: null or false, Closed: null or false,
                    Search: null,
                }, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(OpportunitiesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.OpportunityId is { } id)
        {
            var one = await opportunities.GetAsync(id, cancellationToken);
            return new ProtonToolOutput(new OpportunityDetail(
                Row(one.Summary),
                one.IntroducedBy,
                one.Contact is { } contact ? new OpportunityContactOnFile(contact.Name, contact.Role, OnFile(contact)) : null,
                one.Client is { } client ? client.Name ?? "a client you can't see" : null,
                one.SameCompany.Select(s => $"{s.Name} ({SocialWords.Of(s.Stage)}, id {s.Id})").ToList(),
                one.History.Take(MaxHistory).Select(e => new OpportunityHistoryRow(clock.Local(e.At), e.By.Name, What(e), e.Text)).ToList()),
                [Ref(one.Summary)]);
        }

        var query = new OpportunitiesQuery
        {
            Show = input.Closed == true ? OpportunityShow.Closed : OpportunityShow.Open,
            Stage = input.Stage,
            Source = input.Source,
            OwnerId = input.OwnerId,
            Late = input.Late ?? false,
            WithoutNextStep = input.WithoutNextStep ?? false,
            Search = input.Search,
            PageSize = Max,
        };
        await context.ValidateAsync(query, cancellationToken);
        var list = await opportunities.ListAsync(query, cancellationToken);
        var board = await opportunities.SummaryAsync(cancellationToken);
        return new ProtonToolOutput(new OpportunityList(
            list.Total, list.Items.Select(Row).ToList(), board.Open, board.Late, board.WithoutNextStep, board.ReachedThisMonth),
            list.Items.Select(Ref).ToList());
    }

    private static ProtonRef Ref(OpportunityRowResponse o) => new(ProtonRefType.Opportunity, o.Id, o.Name, DomainCodes.Leads);

    private OpportunityRow Row(OpportunityRowResponse o) => new(
        o.Id, o.Name, o.Organisation, o.Service is { } service ? SocialWords.Of(service) : null, o.Market, o.City, SocialWords.Of(o.Source),
        SocialWords.Of(o.Stage), clock.Local(o.StageSince), o.Owner.Id, o.Owner.Name, o.NextStep, o.NextStepOn, o.Late,
        o.LostReason is { } reason ? SocialWords.Of(reason) : null);

    private static string OnFile(OpportunityContactResponse contact) => (contact.Email, contact.Phone) switch
    {
        (not null, not null) => "email and phone on file, on its page",
        (not null, null) => "email on file, on its page",
        (null, not null) => "phone on file, on its page",
        _ => "no email or phone on file",
    };

    private static string What(OpportunityEventResponse e) => e.Kind switch
    {
        OpportunityEventKind.Moved => $"moved from {SocialWords.Of(e.FromStage!.Value)} to {SocialWords.Of(e.ToStage!.Value)}",
        OpportunityEventKind.Created => $"added at {SocialWords.Of(e.ToStage!.Value)}",
        OpportunityEventKind.Owner => "new owner",
        _ => SocialWords.Of(e.Kind).Replace('_', ' '),
    };
}
