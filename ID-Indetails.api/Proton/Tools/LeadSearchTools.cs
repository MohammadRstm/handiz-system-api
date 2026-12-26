using System.ComponentModel;
using ID_Indetails.api.Business.Research;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.LeadSearch;
using ID_Indetails.api.DTO.Response.LeadSearch;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.LeadSearch.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record LeadsInput
{
    [Description("One lead's id: its row then holds what the check found, why it was labelled so, what found it and the deeper look's note.")]
    public long? LeadId { get; init; }

    [Description("Only leads in this market: a two-letter country code such as LB or GH.")]
    public string? Market { get; init; }

    [Description("Only leads searched in this language: ar, fr or en.")]
    public string? Language { get; init; }

    [Description("Only leads with this label: qualified_explicit, qualified_indirect, prospect_only, expired, irrelevant, unverifiable or fabricated.")]
    public LeadLabel? Label { get; init; }

    [Description("Only leads in this status: new, shortlisted or dismissed.")]
    public LeadStatus? Status { get; init; }

    [Description("Only leads whose deadline is before this day (yyyy-MM-dd).")]
    public DateOnly? DeadlineBefore { get; init; }

    [Description("Also expired and dismissed leads, which are left out unless a filter asks for them.")]
    public bool? IncludeHidden { get; init; }
}

/// <param name="Site">The address of the page it was found on, without its path.</param>
/// <param name="ExistingClient">existing or possible, when it matched one of the company's clients.</param>
public sealed record LeadRow(
    long Id, string Who, string? Market, string? Service, string Stage, string Label, DateOnly? Deadline, decimal Score, string Status,
    string? ExistingClient, string Site);

public sealed record LeadsList(int Count, IReadOnlyList<LeadRow> Leads);

/// <param name="Who">The organisation, or "a private person" (whose name is never kept).</param>
/// <param name="Description">The check's own summary of the opportunity, in English.</param>
/// <param name="Published">When the page says it was published, or the search's estimate (<paramref name="PublishedFrom"/>).</param>
/// <param name="Client">The client it matched: named only for someone who may see that client.</param>
/// <param name="FoundBy">The objectives that found it.</param>
/// <param name="Quotes">How many quotes back it; they are on the lead's page, never read here.</param>
/// <param name="DeeperLook">The deeper look's note, when one was done.</param>
/// <param name="CanLookDeeper">A deeper look may be started from the lead's page.</param>
public sealed record LeadDetail(
    long Id, string Who, string? Description, string? Service, string? Market, string? City, string? Language, string Stage, string Intent,
    string Label, string? LabelReason, DateOnly? Published, string? PublishedFrom, DateOnly? Deadline, decimal Score, string Status, string? Note,
    string? DecidedBy, string? Decided, string? Client, IReadOnlyList<string> FoundBy, int Quotes, string? DeeperLook, string? LookedInto,
    bool CanLookDeeper, string Site, string Checked);

/// <summary>
/// The leads Lead Search found, as its Leads page lists them. The quotes are never read: they are the web pages' own words,
/// shown only on the lead's page.
/// </summary>
public sealed class GetLeadsTool(ILeadService leads, IClock clock) : ProtonReadTool<LeadsInput>
{
    private const int Max = 50;

    public override string Name => "get_leads";

    public override string Description =>
        "The business opportunities Lead Search found on the web (the Leads area): each lead's organisation, market, service, " +
        "stage, label (qualified_explicit or qualified_indirect when it qualified), deadline, score, status (new, shortlisted, dismissed) and whether it " +
        "matched an existing client, soonest deadline first. With lead_id, one lead in full: the check's summary and reason, " +
        "dates, what found it, the note and the deeper look. Expired and dismissed leads only when asked for.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<LeadsController>(nameof(LeadsController.List));

    public override string? OnlyInDomain => DomainCodes.Leads;

    protected override ProtonShown ShownOf(LeadsInput input, ProtonToolOutput output, ProtonToolContext context)
        => input.LeadId is { } lead
            ? ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.LeadSearchLead, lead))
            : ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.LeadSearchLeads)).NearWhen(
                input is not { Market: null, Language: null, Label: null, Status: null, DeadlineBefore: null, IncludeHidden: null or false }, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(LeadsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.LeadId is { } id)
        {
            var lead = await leads.GetAsync(id, cancellationToken);
            return new ProtonToolOutput(new LeadDetail(
                lead.Id,
                Who(lead.Organisation, lead.PrivatePerson),
                lead.Description,
                Words(lead.Service),
                lead.Market,
                lead.City,
                lead.Language,
                SocialWords.Of(lead.Stage),
                SocialWords.Of(lead.Intent),
                SocialWords.Of(lead.Label),
                lead.LabelReason,
                lead.PublishedOn,
                Words(lead.DateSource),
                lead.Deadline,
                lead.Score,
                SocialWords.Of(lead.Status),
                lead.Note,
                lead.DecidedBy?.Name,
                clock.Local(lead.DecidedAt),
                lead.Client is { } client ? (client.Name is { } name ? $"{name} ({SocialWords.Of(client.Match)})" : SocialWords.Of(client.Match)) : null,
                lead.FoundBy.Select(f => f.ObjectiveCode).Distinct().ToList(),
                lead.Evidence.Count,
                lead.DeeperLookNote,
                clock.Local(lead.LookedIntoAt),
                lead.CanLookDeeper,
                Site(lead.Url),
                clock.Local(lead.CheckedAt)), []);
        }

        var query = new LeadsQuery
        {
            Market = input.Market,
            Language = input.Language,
            Label = input.Label,
            Status = input.Status,
            DeadlineBefore = input.DeadlineBefore,
            IncludeHidden = input.IncludeHidden ?? false,
            PageSize = Max,
        };
        await context.ValidateAsync(query, cancellationToken);
        var list = await leads.ListAsync(query, cancellationToken);
        return new ProtonToolOutput(new LeadsList(list.Total, list.Items.Select(l => new LeadRow(
            l.Id,
            Who(l.Organisation, l.PrivatePerson),
            l.Market,
            Words(l.Service),
            SocialWords.Of(l.Stage),
            SocialWords.Of(l.Label),
            l.Deadline,
            l.Score,
            SocialWords.Of(l.Status),
            Words(l.ClientMatch),
            Site(l.Url))).ToList()), []);
    }

    private static string Who(string? organisation, bool privatePerson)
        => privatePerson ? "a private person" : organisation ?? "an unnamed organisation";

    private static string? Words<T>(T? value) where T : struct, Enum => value is { } v ? SocialWords.Of(v) : null;

    private static string Site(string url) => ResearchUrls.Host(url);
}

public sealed record LeadSearchesInput
{
    [Description("One search's id: what it spent with each provider.")]
    public long? SearchId { get; init; }

    [Description("What a search would cost now and whether it can start, instead of the list.")]
    public bool? Estimate { get; init; }
}

/// <param name="Kind">search or deeper_look.</param>
/// <param name="Stopped">Why it stopped early: search_cap, month_cap, provider_refused or provider_unavailable.</param>
/// <param name="Results">Pages the search came back with; <paramref name="Kept"/> passed triage; <paramref name="Checked"/> were read.</param>
public sealed record LeadSearchRow(
    long Id, string Kind, long? LeadId, string? StartedBy, string Status, string? Stopped, decimal EstimateUsd, decimal CapUsd, decimal SpentUsd,
    int Objectives, int Results, int Kept, int Checked, int Qualified, string Queued, string? Finished);

/// <param name="CanRun">This user may start a search or a deeper look.</param>
public sealed record LeadSearchesList(int Count, decimal SpentThisMonthUsd, decimal MonthCapUsd, decimal LeftThisMonthUsd, bool CanRun, IReadOnlyList<LeadSearchRow> Searches);

/// <summary>Lead Search's searches and deeper looks: how they ended and what they cost, as its Searches page shows them.</summary>
public sealed class GetLeadSearchesTool(ILeadSearchRunService runs, IClock clock) : ProtonReadTool<LeadSearchesInput>
{
    private const int Max = 20;

    public override string Name => "get_lead_searches";

    public override string Description =>
        "Lead Search's searches and deeper looks (the Leads area), newest first: who started each, how it ended, what it was " +
        "estimated to cost, its cap and what it spent in US dollars, and how many pages it found, kept, read and qualified; " +
        "with this month's spend against the monthly cap. With search_id, one search's cost by provider. With estimate, what a " +
        "new search would cost now and why it couldn't start (lead_search_busy, lead_search_over_cap, research_not_configured).";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<LeadSearchesController>(nameof(LeadSearchesController.List));

    public override string? OnlyInDomain => DomainCodes.Leads;

    protected override ProtonShown ShownOf(LeadSearchesInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(input switch
        {
            { Estimate: true } => ProtonResultPlace.OnSurface(ProtonSurface.StartLeadSearch),
            { SearchId: { } search } => ProtonResultPlace.Of(ProtonRefType.LeadSearchRun, search),
            _ => ProtonResultPlace.OnPage(ProtonPage.LeadSearchSearches, spot: ProtonSpot.SearchesList),
        });

    protected override async Task<ProtonToolOutput> RunAsync(LeadSearchesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Estimate == true)
        {
            return new ProtonToolOutput(await runs.EstimateAsync(cancellationToken), []);
        }

        if (input.SearchId is { } id)
        {
            var detail = await runs.GetAsync(id, cancellationToken);
            return new ProtonToolOutput(new { search = Row(detail.Run), anthropic_usd = detail.AnthropicUsd, exa_usd = detail.ExaUsd }, []);
        }

        var list = await runs.ListAsync(new LeadSearchRunsQuery { PageSize = Max }, cancellationToken);
        return new ProtonToolOutput(new LeadSearchesList(
            list.Total, list.Month.SpentUsd, list.Month.CapUsd, list.Month.LeftUsd, list.CanRun, list.Items.Select(Row).ToList()), []);
    }

    private LeadSearchRow Row(LeadSearchRunResponse r) => new(
        r.Id, SocialWords.Of(r.Kind), r.LeadId, r.StartedBy?.Name, SocialWords.Of(r.Status), r.StopReason is { } stop ? SocialWords.Of(stop) : null,
        r.EstimateUsd, r.CapUsd, r.SpentUsd, r.Objectives, r.Results, r.Kept, r.Checked, r.Qualified, clock.Local(r.QueuedAt), clock.Local(r.FinishedAt));
}

public sealed record LeadSearchSetupInput
{
    [Description("Also the objectives that are switched off. Leave out for the active ones only.")]
    public bool? IncludeInactive { get; init; }

    [Description("Only the objectives of this market, by its code (such as LB).")]
    public string? Market { get; init; }

    [Description("Only the objectives whose code, city, category or brief holds these words.")]
    public string? Search { get; init; }
}

public sealed record LeadMarketRow(string Code, string Name, IReadOnlyList<string> Languages);

/// <param name="Window">signal (a plan or project being talked about) or tender (a published call).</param>
/// <param name="Queries">The web searches it sends, as the setup page lists them.</param>
/// <param name="NeedsReview">Its queries were changed by hand and are waiting for someone to check them.</param>
public sealed record LeadObjectiveRow(
    long Id, string Code, string Market, string Language, bool Dialect, string? City, string Category, string Window, string Intent, string Brief,
    IReadOnlyList<string> Queries, bool Active, bool HighValue, bool NeedsReview);

/// <param name="Description">The company as every search describes it.</param>
/// <param name="PagesToCheck">How many pages a search reads at most.</param>
/// <param name="CanEdit">This user may change the setup, on its page.</param>
/// <param name="Objectives">How many objectives there are in all.</param>
/// <param name="Matching">How many match what was asked; at most the first 20 of them are in <paramref name="Shown"/>.</param>
public sealed record LeadSearchSetup(
    string Description, IReadOnlyList<string> Services, IReadOnlyList<string> ProjectTypes, IReadOnlyList<LeadMarketRow> Markets,
    IReadOnlyList<string> IdealClients, IReadOnlyList<string> Exclusions, IReadOnlyList<string> Signals, int PagesToCheck, string Updated,
    string? UpdatedBy, bool CanEdit, int Objectives, int Matching, IReadOnlyList<LeadObjectiveRow> Shown);

/// <summary>Lead Search's setup as its page shows it: the profile every search is given and the objectives. No provider key is part of it.</summary>
public sealed class GetLeadSearchSetupTool(ILeadSearchSetupService setup, IClock clock) : ProtonReadTool<LeadSearchSetupInput>
{
    public override string Name => "get_lead_search_setup";

    public override string Description =>
        "Lead Search's setup (the Leads area's Setup page): the company profile every search is given (its description, " +
        "services, project types, markets with their languages, ideal clients, exclusions, signals and how many pages a search " +
        "reads) and its objectives: each one's code, market, language, city, category, window, intent, brief and web queries, " +
        "and whether it is active, at most 20 at a time (narrow them by market or words). Proton never changes them: that is " +
        "done on the page.";

    private const int MaxShown = 20;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<LeadSearchSetupController>(nameof(LeadSearchSetupController.GetSettings));

    public override string? OnlyInDomain => DomainCodes.Leads;

    protected override ProtonShown ShownOf(LeadSearchSetupInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.LeadSearchSetup));

    protected override async Task<ProtonToolOutput> RunAsync(LeadSearchSetupInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var s = await setup.GetSettingsAsync(cancellationToken);
        var objectives = (await setup.ListObjectivesAsync(cancellationToken)).Items;
        var words = input.Search?.Trim();
        var matching = objectives
            .Where(o => o.Active || input.IncludeInactive == true)
            .Where(o => string.IsNullOrWhiteSpace(input.Market) || string.Equals(o.Market, input.Market.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(o => string.IsNullOrEmpty(words) || new[] { o.Code, o.City, o.Category, o.Brief }.Any(t => t?.Contains(words, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
        var shown = matching.Take(MaxShown).Select(o => new LeadObjectiveRow(
            o.Id, o.Code, o.Market, o.Language, o.Dialect, o.City, o.Category, SocialWords.Of(o.Window), SocialWords.Of(o.Intent), o.Brief,
            o.Queries, o.Active, o.HighValue, o.NeedsReview)).ToList();
        return new ProtonToolOutput(new LeadSearchSetup(
            s.Description, s.Services, s.ProjectTypes, s.Markets.Select(m => new LeadMarketRow(m.Code, m.Name, m.Languages)).ToList(),
            s.IdealClients, s.Exclusions, s.Signals, s.PagesToCheck, clock.Local(s.UpdatedAt), s.UpdatedBy?.Name, s.CanEdit,
            objectives.Count, matching.Count, shown), []);
    }
}
