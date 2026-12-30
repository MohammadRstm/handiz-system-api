using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Insights.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record PipelineInput;

/// <summary>The pipeline as GET /api/finance/insights/company/pipeline returns it, with how to read it.</summary>
public sealed record Pipeline(PipelineResponse Figures, string Note);

/// <summary>
/// The company's pipeline (15 Dec 2026): leads worth a look, open opportunities by stage, prices sent to clients and not agreed, agreed work not yet
/// invoiced and invoices not yet paid. Every figure is worked out in code from what is recorded; it reads both
/// businesses' billing, so it is heavy.
/// </summary>
public sealed class ReadPipelineTool(IPipelineService pipeline) : ProtonReadTool<PipelineInput>
{
    public override string Name => "read_pipeline";

    public override string Description =>
        "The company's pipeline today, from the first sign of work to money owed, in USD: leads worth a look (shortlisted, " +
        "or new and qualified by Lead Search, with their deadlines; only for users who can see Lead Search), how many open " +
        "opportunities are at each stage of the board (counts only; `get_opportunities` has the opportunities themselves), prices sent to " +
        "clients and not yet agreed (Execution's client BOQs and VOs: what each would add, how long it has waited and " +
        "whether it is worth chasing), open client sites with no price yet, the agreed work not yet invoiced on open " +
        "projects, and invoices not yet paid (overdue and due soon). Use it for \"what's in the pipeline\", \"what work is " +
        "coming\", \"which quotes should we chase\", \"what can we still bill\", \"who owes us\", and before advising on " +
        "where the next money comes from. Never add figures up yourself: the totals are in it.";

    public override bool Heavy => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceInsightsController>(nameof(FinanceInsightsController.Pipeline));

    protected override ProtonShown ShownOf(PipelineInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnCompanyTab(ProtonCompanyTab.Pipeline));

    protected override async Task<ProtonToolOutput> RunAsync(PipelineInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var p = await pipeline.PipelineAsync(cancellationToken);
        var refs = p.Businesses
            .SelectMany(b => b.Quoted.Items.Select(q => (q.ProjectId, q.ProjectTitle, b.Domain))
                .Concat(b.Agreed.TopToBill.Select(t => (t.ProjectId, t.Title, b.Domain)))
                .Concat(b.Unpriced.Select(u => (u.ProjectId, u.Title, b.Domain))))
            .DistinctBy(r => r.ProjectId)
            .Select(r => new ProtonRef(ProtonRefType.Project, r.ProjectId, r.Item2, r.Domain))
            .ToList();
        var today = new DayRange(p.Today, p.Today);

        return new ProtonToolOutput(
            new Pipeline(p,
                "In USD, worked out in code: quote them, never your own sums. Quoted `revenue` leaves TVA out and `client_total` is " +
                "what the client would pay; to bill, outstanding, overdue and due soon include TVA, as clients are billed: say which " +
                "you mean. A quote is a price sent, not work won: never add it to money expected. Leads and opportunities carry no money, " +
                "and an opportunity made from a lead can be in both: never add them up. " +
                (p.Leads is null ? "Leads are left out: this user can't see Lead Search; say so if asked. " : "") +
                (p.Opportunities is null ? "Opportunities are left out: this user can't see the opportunity board; say so if asked. " : "") +
                "When advising, recommend one next step (the quote to chase, the invoice to follow up, the lead to answer first) " +
                "and say which figure it rests on."),
            refs, today)
        {
            Basis = ProtonInsights.Basis("The company's pipeline", today, false, "the whole company", p.Basis,
                [$"Due soon is within {p.DueSoonDays} days; a quote is worth chasing after {p.ChaseQuoteDays} days."]),
        };
    }
}
