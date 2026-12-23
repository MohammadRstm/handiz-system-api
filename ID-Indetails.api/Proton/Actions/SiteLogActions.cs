using System.ComponentModel;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Execution.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="LogId">The log corrected; null for a new one.</param>
/// <param name="Before">A corrected log's text when proposed: if it changed since, the card would put the old one back.</param>
public sealed record SiteLogArgs(long ProjectId, string Title, long? LogId, SaveSiteLogRequest Request, string? Before);

public sealed record SiteLogInput : ProtonActionInput
{
    [Description("The site the log is about (list_my_sites gives them). Needed for a new log.")]
    public long? ProjectId { get; init; }

    [Description("To correct one of the user's own logs from today: its id (list_my_site_logs gives it). Leave out for a new log.")]
    public long? LogId { get; init; }

    [Description("The whole log, in the user's own words: what happened on site today. Never add to what they said.")]
    public required string Text { get; init; }
}

/// <summary>
/// Writes today's daily log for a site the user oversees (POST /api/projects/{id}/site-logs), or corrects one of the
/// user's own logs on the day it was written (PUT /api/site-logs/{id}), once confirmed. A log is always the signed-in
/// person's: only a site's own staff write its logs, the site must be open, and after midnight a log stands. A voice
/// note on a corrected log is kept; Proton can't record one.
/// </summary>
public sealed class ProposeSiteLogTool(ISiteLogService siteLogs) : ProtonActionTool<SiteLogInput, SiteLogArgs>
{
    private static readonly ProtonEndpoint Correct = ProtonEndpoint.OfWrite<SiteLogsController>(nameof(SiteLogsController.Update));

    public override string Name => "propose_site_log";

    public override string Description =>
        "Propose writing today's daily log for an Execution site the user oversees, or correcting one of their own logs " +
        "written today (log_id). The text is the user's own words. Only a site's staff write its logs, on an open site, " +
        "and a log can be changed only until midnight of the day it was written.";

    // the staff member's own daily log, else everyone's daily logs for an admin
    protected override ProtonResultPlace PlaceOf(SiteLogArgs args, ProtonActionDone done)
        => ProtonResultPlace.Either(
            ProtonResultPlace.OnPage(ProtonPage.DailyLog, DomainCodes.Execution),
            ProtonResultPlace.OnPage(ProtonPage.SiteLogs, DomainCodes.Execution));

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SiteLogsController>(nameof(SiteLogsController.Create));

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints => [Endpoint, Correct];

    protected override ProtonEndpoint? StepOf(SiteLogArgs args) => args.LogId is null ? Endpoint : Correct;

    protected override async Task<(SiteLogArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SiteLogInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var text = input.Text.Trim();
        if (input.LogId is { } logId)
        {
            var log = await TodaysLogAsync(logId, context, cancellationToken)
                ?? throw new ProtonToolInputException(
                    "No log the user wrote today has that id: a log is changed only by the person who wrote it, until midnight of its day. After that it stands.");
            if (input.ProjectId is { } asked && asked != log.Project.Id)
            {
                throw new ProtonToolInputException($"That log is about {log.Project.Title}, not the site named.");
            }

            if (log.Body == text)
            {
                throw new ProtonToolInputException("The log already says that.");
            }

            // the update replaces the whole log: its voice note is sent back as it is, so it stays
            var request = new SaveSiteLogRequest { Body = text, VoiceFileId = log.VoiceNote?.Id };
            return (new SiteLogArgs(log.Project.Id, log.Project.Title, log.Id, request, log.Body),
                new ProtonPreview($"Correct your daily log for {log.Project.Title}", [new ProtonChange("Log", log.Body, text)],
                    (log.VoiceNote is null, log.Photos.Count == 0) switch
                    {
                        (true, true) => "It can be changed until midnight.",
                        (false, true) => "Its voice note stays. It can be changed until midnight.",
                        (true, false) => "Its photos stay. It can be changed until midnight.",
                        _ => "Its voice note and photos stay. It can be changed until midnight.",
                    }),
                Ref(log.Project.Id, log.Project.Title));
        }

        var projectId = input.ProjectId ?? throw new ProtonToolInputException("Name the site the log is about.");
        var site = (await siteLogs.MySitesAsync(cancellationToken)).FirstOrDefault(s => s.Id == projectId);
        // the service's own rules: only the site's staff write here, on an open site
        SiteTeamRules.CheckOnTeam(site is not null).ThrowIfDenied();
        SiteRules.CheckOpen(DomainCodes.Execution, site!.Status, revenueLocked: false).ThrowIfDenied();
        return (new SiteLogArgs(site.Id, site.Title, null, new SaveSiteLogRequest { Body = text }, null),
            new ProtonPreview($"Write today's daily log for {site.Title}", [new ProtonChange("Log", null, text)],
                "It is written as yours, for today, and can be changed until midnight."),
            Ref(site.Id, site.Title));
    }

    protected override object? RequestOf(SiteLogArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(SiteLogArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.LogId is not { } logId)
        {
            await siteLogs.CreateAsync(args.ProjectId, args.Request, cancellationToken);
            return new ProtonActionDone($"Wrote today's daily log for {args.Title}.", "project", args.ProjectId, [Ref(args.ProjectId, args.Title)]);
        }

        if ((await TodaysLogAsync(logId, context, cancellationToken))?.Body is { } now && now != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The log changed since Proton proposed this. Ask again.");
        }

        // a log gone from today's (midnight passed) is refused by the service's own rule (site_log_locked)
        await siteLogs.UpdateAsync(logId, args.Request, cancellationToken);
        return new ProtonActionDone($"Corrected your daily log for {args.Title}.", "project", args.ProjectId, [Ref(args.ProjectId, args.Title)]);
    }

    /// <summary>One of the user's own logs from today, the only ones they can change; null when it isn't one.</summary>
    private async Task<SiteLogResponse?> TodaysLogAsync(long logId, ProtonToolContext context, CancellationToken cancellationToken)
        => (await siteLogs.MineAsync(new SiteLogListQuery { From = context.Today, To = context.Today, PageSize = 100 }, cancellationToken))
            .Items.FirstOrDefault(l => l.Id == logId && l.CanEdit);

    private static ProtonRef Ref(long id, string title) => new(ProtonRefType.Project, id, title, DomainCodes.Execution);
}
