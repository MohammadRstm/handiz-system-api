using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Finance.Intelligence;

/// <summary>
/// The company's pipeline, from the first sign of work to the money in the bank: leads Lead Search found, prices sent to
/// clients and not yet agreed, agreed work not yet invoiced, and invoices not yet paid. Every figure is worked out here
/// from what is recorded, so whoever reads it (Proton included) never adds up or guesses a figure of its own.
/// </summary>
public static class PipelineRules
{
    /// <param name="DueSoonDays">An invoice due within this many days, or a lead's deadline within them, is "due soon".</param>
    /// <param name="ChaseQuoteDays">A price sent this many days ago or more and still not agreed is worth chasing.</param>
    /// <param name="TopItems">How many quotes, projects and leads each list names.</param>
    public sealed record Settings(int DueSoonDays, int ChaseQuoteDays, int TopItems);

    /// <summary>An open client site with its rates, and whether its client BOQ is agreed.</summary>
    public sealed record Site(long ProjectId, string Title, string? ClientName, decimal SupervisionRate, decimal TvaRate, bool ClientBoqAgreed);

    /// <summary>A client BOQ or VO still a draft that was sent to the client at least once.</summary>
    /// <param name="WorkUsd">Its work total; <paramref name="PermitsUsd"/> are charged as they are.</param>
    public sealed record SentDraft(long BoqId, long ProjectId, BoqKind Kind, string? Number, string Title, decimal WorkUsd, decimal PermitsUsd,
        DateOnly FirstSentOn, DateOnly LastSentOn);

    /// <param name="Revenue">Work, supervision and permits: what it would add to the agreed amount, TVA left out.</param>
    /// <param name="ClientTotal">What the client would pay, TVA included.</param>
    public sealed record Quote(long BoqId, long ProjectId, string ProjectTitle, string? ClientName, BoqKind Kind, string? Number, string Title,
        decimal Revenue, decimal ClientTotal, DateOnly FirstSentOn, DateOnly LastSentOn, int DaysWaiting, bool Chase);

    public sealed record Quoted(int Count, decimal Revenue, decimal ClientTotal, int ToChase, IReadOnlyList<Quote> Items);

    /// <summary>An open client project's billing, TVA included, as the client is billed.</summary>
    /// <param name="ToBill">Agreed and not yet invoiced, less what was paid on account.</param>
    /// <param name="Outstanding">Invoiced and not yet paid.</param>
    public sealed record AgreedProject(long ProjectId, string Title, string? ClientName, decimal ToBill, decimal Outstanding, decimal Overdue);

    /// <param name="DueOn">Null when the invoice has no due day.</param>
    public sealed record OpenInvoice(DateOnly? DueOn, decimal Balance);

    /// <param name="DueSoon">Open invoices not overdue that fall due within the due-soon days.</param>
    public sealed record Agreed(int OpenProjects, decimal ToBill, decimal Outstanding, decimal Overdue, int OverdueCount, decimal DueSoon,
        IReadOnlyList<AgreedProject> TopToBill);

    public sealed record Lead(long Id, string? Organisation, string? Market, LeadStage Stage, LeadLabel Label, LeadStatus Status, DateOnly? Deadline,
        decimal Score, bool ExistingClient);

    /// <param name="NewQualified">New leads Lead Search qualified, not yet shortlisted or dismissed.</param>
    /// <param name="DeadlineSoon">Shortlisted or new qualified leads whose deadline falls within the due-soon days.</param>
    public sealed record Leads(int Shortlisted, int NewQualified, int DeadlineSoon, IReadOnlyList<Lead> Top);

    /// <summary>
    /// The prices sent and not agreed. A site whose client BOQ is agreed has no client draft waiting: its other drafts
    /// were alternatives. A site with none agreed counts only its latest sent client draft, since one can be agreed. Each
    /// VO sent and not agreed counts on its own. A draft's figures are its total as it stands now, priced at the site's
    /// rates.
    /// </summary>
    public static Quoted QuotesOf(IEnumerable<SentDraft> drafts, IReadOnlyDictionary<long, Site> sites, DateOnly today, Settings settings)
    {
        var waiting = drafts
            .Where(d => sites.ContainsKey(d.ProjectId))
            .GroupBy(d => d.ProjectId)
            .SelectMany(g =>
            {
                var site = sites[g.Key];
                var clientDraft = site.ClientBoqAgreed
                    ? []
                    : g.Where(d => d.Kind == BoqKind.Client).OrderByDescending(d => d.LastSentOn).ThenByDescending(d => d.BoqId).Take(1);
                var vos = site.ClientBoqAgreed ? g.Where(d => d.Kind == BoqKind.Vo) : [];
                return clientDraft.Concat(vos).Select(d => QuoteOf(d, site, today, settings));
            })
            .OrderByDescending(q => q.Chase)
            .ThenByDescending(q => q.ClientTotal)
            .ToList();

        return new Quoted(waiting.Count, waiting.Sum(q => q.Revenue), waiting.Sum(q => q.ClientTotal), waiting.Count(q => q.Chase),
            waiting.Take(settings.TopItems).ToList());
    }

    private static Quote QuoteOf(SentDraft d, Site site, DateOnly today, Settings settings)
    {
        var price = ExecutionPricing.PriceOf(d.WorkUsd, d.PermitsUsd, site.SupervisionRate, site.TvaRate);
        var days = Math.Max(0, today.DayNumber - d.LastSentOn.DayNumber);
        return new Quote(d.BoqId, d.ProjectId, site.Title, site.ClientName, d.Kind, d.Number, d.Title, price.Net, price.Gross, d.FirstSentOn,
            d.LastSentOn, days, days >= settings.ChaseQuoteDays);
    }

    /// <summary>
    /// The agreed work of the open client projects: what is left to invoice and what is invoiced and unpaid, with the
    /// projects that have most left to invoice. Invoices due soon are counted over every open invoice of the business,
    /// since a completed project can still be owed.
    /// </summary>
    public static Agreed AgreedOf(IReadOnlyCollection<AgreedProject> projects, IEnumerable<OpenInvoice> openInvoices, DateOnly today, Settings settings)
    {
        var open = openInvoices.ToList();
        var overdue = open.Where(i => i.DueOn is { } due && due < today).ToList();
        var dueSoon = open.Where(i => i.DueOn is { } due && due >= today && due.DayNumber - today.DayNumber <= settings.DueSoonDays).Sum(i => i.Balance);

        return new Agreed(
            projects.Count,
            projects.Sum(p => p.ToBill),
            open.Sum(i => i.Balance),
            overdue.Sum(i => i.Balance),
            overdue.Count,
            dueSoon,
            projects.Where(p => p.ToBill > 0).OrderByDescending(p => p.ToBill).Take(settings.TopItems).ToList());
    }

    /// <summary>
    /// The leads worth a look: every shortlisted lead and every new lead Lead Search qualified, shortlisted first, then
    /// the soonest deadline, then the best score. Expired and dismissed leads are left out.
    /// </summary>
    public static Leads LeadsOf(IEnumerable<Lead> leads, DateOnly today, Settings settings)
    {
        var worth = leads
            .Where(l => l.Label != LeadLabel.Expired && l.Status != LeadStatus.Dismissed)
            .Where(l => l.Status == LeadStatus.Shortlisted || IsQualified(l.Label))
            .Where(l => l.Deadline is not { } deadline || deadline >= today)
            .ToList();

        return new Leads(
            worth.Count(l => l.Status == LeadStatus.Shortlisted),
            worth.Count(l => l.Status == LeadStatus.New),
            worth.Count(l => l.Deadline is { } d && d.DayNumber - today.DayNumber <= settings.DueSoonDays),
            worth.OrderByDescending(l => l.Status == LeadStatus.Shortlisted)
                .ThenBy(l => l.Deadline ?? DateOnly.MaxValue)
                .ThenByDescending(l => l.Score)
                .Take(settings.TopItems)
                .ToList());
    }

    public static bool IsQualified(LeadLabel label) => label is LeadLabel.QualifiedExplicit or LeadLabel.QualifiedIndirect;
}
