using ID_Indetails.api.Business.Finance.Intelligence;
using ID_Indetails.api.DTO.Response.Opportunities;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Insights;

/// <summary>
/// A price sent to a client and not yet agreed, in USD. <c>revenue</c> leaves TVA out; <c>clientTotal</c> is what the
/// client would pay. <c>chase</c> is true once it has waited the owner's chase days.
/// </summary>
public sealed record PipelineQuoteResponse(
    long BoqId,
    long ProjectId,
    string ProjectTitle,
    string? ClientName,
    BoqKind Kind,
    string? Number,
    string Title,
    decimal Revenue,
    decimal ClientTotal,
    DateOnly FirstSentOn,
    DateOnly LastSentOn,
    int DaysWaiting,
    bool Chase)
{
    public static PipelineQuoteResponse Of(PipelineRules.Quote q) => new(q.BoqId, q.ProjectId, q.ProjectTitle, q.ClientName, q.Kind, q.Number, q.Title,
        q.Revenue, q.ClientTotal, q.FirstSentOn, q.LastSentOn, q.DaysWaiting, q.Chase);
}

/// <summary>Prices sent and waiting for the client's yes: how many, what they add up to, how many to chase, the biggest.</summary>
public sealed record PipelineQuotedResponse(int Count, decimal Revenue, decimal ClientTotal, int ToChase, IReadOnlyList<PipelineQuoteResponse> Items)
{
    public static PipelineQuotedResponse Of(PipelineRules.Quoted q) => new(q.Count, q.Revenue, q.ClientTotal, q.ToChase, q.Items.Select(PipelineQuoteResponse.Of).ToList());
}

/// <summary>An open client project's agreed money still to come, TVA included as it is billed.</summary>
public sealed record PipelineProjectResponse(long ProjectId, string Title, string? ClientName, decimal ToBill, decimal Outstanding, decimal Overdue)
{
    public static PipelineProjectResponse Of(PipelineRules.AgreedProject p) => new(p.ProjectId, p.Title, p.ClientName, p.ToBill, p.Outstanding, p.Overdue);
}

/// <summary>
/// Agreed work, TVA included as it is billed: what is left to invoice on the open client projects, what is invoiced and
/// unpaid (overdue, and due within the due-soon days), and the projects with most left to invoice.
/// </summary>
public sealed record PipelineAgreedResponse(
    int OpenProjects,
    decimal ToBill,
    decimal Outstanding,
    decimal Overdue,
    int OverdueCount,
    decimal DueSoon,
    IReadOnlyList<PipelineProjectResponse> TopToBill)
{
    public static PipelineAgreedResponse Of(PipelineRules.Agreed a) => new(a.OpenProjects, a.ToBill, a.Outstanding, a.Overdue, a.OverdueCount, a.DueSoon,
        a.TopToBill.Select(PipelineProjectResponse.Of).ToList());
}

/// <summary>An open client site with no price agreed and none sent: work the company has but hasn't priced.</summary>
public sealed record PipelineUnpricedResponse(long ProjectId, string Title, string? ClientName);

/// <summary>One business's pipeline. Design has no quotes (its price is typed in), so its <c>quoted</c> is empty.</summary>
public sealed record PipelineBusinessResponse(string Domain, PipelineQuotedResponse Quoted, PipelineAgreedResponse Agreed, IReadOnlyList<PipelineUnpricedResponse> Unpriced);

/// <summary>A lead worth a look. Whether it is an existing client is said, never which, here.</summary>
public sealed record PipelineLeadResponse(long Id, string? Organisation, string? Market, LeadStage Stage, LeadLabel Label, LeadStatus Status,
    DateOnly? Deadline, decimal Score, bool ExistingClient)
{
    public static PipelineLeadResponse Of(PipelineRules.Lead l) => new(l.Id, l.Organisation, l.Market, l.Stage, l.Label, l.Status, l.Deadline, l.Score,
        l.ExistingClient);
}

/// <summary>The leads worth a look: shortlisted, new and qualified, and those whose deadline is near. No money: leads have none.</summary>
public sealed record PipelineLeadsResponse(int Shortlisted, int NewQualified, int DeadlineSoon, IReadOnlyList<PipelineLeadResponse> Top)
{
    public static PipelineLeadsResponse Of(PipelineRules.Leads l) => new(l.Shortlisted, l.NewQualified, l.DeadlineSoon, l.Top.Select(PipelineLeadResponse.Of).ToList());
}

/// <summary>
/// The open opportunities by the stage they are at, and how many are late or have no next step. Counts only: the board
/// holds no money.
/// </summary>
public sealed record PipelineOpportunitiesResponse(int Open, int Research, int Contacted, int Meeting, int Proposal, int Late, int WithoutNextStep)
{
    public static PipelineOpportunitiesResponse Of(OpportunitySummaryResponse board)
    {
        var at = board.Open;
        return new(at.Research + at.Contacted + at.Meeting + at.Proposal, at.Research, at.Contacted, at.Meeting, at.Proposal, board.Late, board.WithoutNextStep);
    }
}

/// <summary>The pipeline's totals over the businesses shown, in USD.</summary>
public sealed record PipelineTotalsResponse(decimal QuotedRevenue, decimal QuotedClientTotal, int QuotesToChase, decimal ToBill, decimal Outstanding,
    decimal Overdue, decimal DueSoon);

/// <summary>
/// The company's pipeline today: the leads (only for holders of lead_search:view, otherwise null), the open opportunities
/// (only for holders of opportunity:view, otherwise null), then each business the caller sees, from prices sent to money owed.
/// </summary>
public sealed record PipelineResponse(
    DateOnly Today,
    int DueSoonDays,
    int ChaseQuoteDays,
    PipelineLeadsResponse? Leads,
    PipelineOpportunitiesResponse? Opportunities,
    IReadOnlyList<PipelineBusinessResponse> Businesses,
    PipelineTotalsResponse Totals,
    InsightBasisResponse Basis);
