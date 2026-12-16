using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Agent;
using ID_Indetails.api.Repositories.Auth.Abstraction;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Social.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Plans a "Plan with Proton" run in the background (docs/social-media.md, "Planning with Proton"). Each campaign is
/// one question to Proton, asked as the person who started the run in a scope of its own: Proton reads the campaign
/// and its material, then schedules its posts with the tool the chat uses, so they wait for approval as ever. Before
/// each campaign the person must still be active and hold <c>social:publish</c> and <c>proton:use</c>, and Proton's
/// own checks (the budget, their allowance) run again.
/// </summary>
public sealed class SocialPlanRunner(
    ISocialPlanRunRepository runs,
    IUnitOfWork unitOfWork,
    SocialNotifier notifier,
    IServiceScopeFactory scopes,
    IHttpContextAccessor accessor,
    SocialPlanRunControl control,
    IClock clock,
    IOptions<ProtonOptions> options,
    ILogger<SocialPlanRunner> logger) : ISocialPlanRunner
{
    private const string Stopped = "Stopped while Proton was planning it.";

    private const string Restarted = "Stopped when the server restarted.";

    /// <summary>How one campaign went. <paramref name="EndsRun"/>: nothing more can be planned (the budget, the person's access).</summary>
    private sealed record Planned(SocialPlanCampaignStatus Status, int Posts, decimal CostUsd, string? Error, string? Summary, bool EndsRun = false);

    public async Task<bool> ProcessNextAsync(CancellationToken stoppingToken)
    {
        if (await runs.NextQueuedAsync(stoppingToken) is not { } id)
        {
            return false;
        }

        if (!await runs.StartRunAsync(id, clock.UtcNow, stoppingToken))
        {
            // stopped before it could start
            return true;
        }

        var token = control.Track(id, stoppingToken);
        try
        {
            var run = (await runs.GetAsync(id, stoppingToken))!;
            logger.LogInformation("Planning run {RunId}: {Campaigns} campaigns.", id, run.Campaigns.Count);
            foreach (var row in run.Campaigns)
            {
                if (token.IsCancellationRequested || await runs.StatusAsync(id, CancellationToken.None) != SocialPlanRunStatus.Running
                    || !await runs.StartCampaignAsync(row.Id, clock.UtcNow, CancellationToken.None))
                {
                    break;
                }

                var planned = await PlanAsync(run, row, token);
                if (stoppingToken.IsCancellationRequested)
                {
                    // the API is stopping: the run is ended failed when it starts again
                    return true;
                }

                await runs.FinishCampaignAsync(
                    id, row.Id, planned.Status, planned.Posts, planned.CostUsd, planned.Error, planned.Summary, clock.UtcNow, CancellationToken.None);
                if (planned.EndsRun)
                {
                    await runs.EndCampaignsAsync(id, SocialPlanCampaignStatus.Queued, SocialPlanCampaignStatus.Failed, planned.Error, clock.UtcNow, CancellationToken.None);
                    break;
                }
            }

            await EndAsync(id, CancellationToken.None);
        }
        finally
        {
            control.Untrack(id);
        }

        return true;
    }

    public async Task<int> EndInterruptedAsync(CancellationToken cancellationToken)
    {
        var interrupted = await runs.RunningAsync(cancellationToken);
        foreach (var id in interrupted)
        {
            var now = clock.UtcNow;
            await runs.EndCampaignsAsync(id, SocialPlanCampaignStatus.Running, SocialPlanCampaignStatus.Failed, Restarted, now, cancellationToken);
            await runs.EndCampaignsAsync(id, SocialPlanCampaignStatus.Queued, SocialPlanCampaignStatus.Skipped, Restarted, now, cancellationToken);
            if (await runs.EndRunAsync(id, SocialPlanRunStatus.Failed, cancellationToken))
            {
                await runs.MarkFinishedAsync(id, now, cancellationToken);
                await notifier.PlanRunEndedAsync((await runs.GetAsync(id, cancellationToken))!, null, cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                logger.LogWarning("Planning run {RunId} was left running by a restart and ended failed.", id);
            }
        }

        return interrupted.Count;
    }

    /// <summary>
    /// Ends the run from its campaigns, unless it was stopped (which stays stopped), and tells whoever started it.
    /// Campaigns still queued (the loop ended early) are skipped.
    /// </summary>
    private async Task EndAsync(long id, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        await runs.EndCampaignsAsync(id, SocialPlanCampaignStatus.Queued, SocialPlanCampaignStatus.Skipped, "Not planned: the run ended before it.", now, cancellationToken);
        var run = (await runs.GetAsync(id, cancellationToken))!;
        await runs.EndRunAsync(id, SocialPlanRules.Outcome(run.Campaigns.Select(c => c.Status).ToList()), cancellationToken);
        await runs.MarkFinishedAsync(id, now, cancellationToken);

        run = (await runs.GetAsync(id, cancellationToken))!;
        await notifier.PlanRunEndedAsync(run, null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Planning run {RunId} ended {Status}: {Posts} posts scheduled, about {CostUsd} USD.",
            id, run.Status, run.Campaigns.Sum(c => c.PostsScheduled), run.CostUsd);
    }

    /// <summary>How one question to Proton went. <paramref name="EndsRun"/>: Proton can't be asked again in this run.</summary>
    private sealed record Asked(SocialPlanCampaignStatus Status, string? Reply, decimal CostUsd, string? Error, bool EndsRun = false);

    /// <summary>
    /// One campaign, asked of Proton as the person who started the run, in a scope of its own. A run given money for
    /// media first asks Proton to have Higgsfield make what the campaign's posts need, waits for it outside the model,
    /// and then asks for the plan with what is ready.
    /// </summary>
    private async Task<Planned> PlanAsync(SocialPlanRun run, SocialPlanRunCampaign row, CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var user = await services.GetRequiredService<IUserRepository>().GetByIdAsync(run.StartedById, CancellationToken.None);
        var access = await services.GetRequiredService<IPermissionService>().GetAccessAsync(run.StartedById, CancellationToken.None);
        if (user is not { Status: UserStatus.Active } || !access.Has(PermissionCodes.SocialPublish) || !access.Has(PermissionCodes.SocialManage) || !access.Has(PermissionCodes.ProtonUse))
        {
            return new Planned(SocialPlanCampaignStatus.Failed, 0, 0, "Whoever started this plan can no longer plan with Proton.", null, EndsRun: true);
        }

        var campaign = await services.GetRequiredService<ISocialCampaignRepository>().GetAsync(row.CampaignId, cancellationToken: CancellationToken.None);
        if (campaign is null)
        {
            return new Planned(SocialPlanCampaignStatus.Failed, 0, 0, "The campaign was removed.", null);
        }

        var principal = StaffPrincipal.For(user);
        using var acting = StaffPrincipal.ActAs(accessor, principal, services);
        var settings = options.Value.SocialPlanning;
        var limits = new ProtonQuestionLimits(settings.MaxToolCalls, settings.MaxRoundTrips, settings.MaxFileReads);
        var started = clock.UtcNow;
        decimal cost = 0;
        string? media = null;

        var generations = services.GetRequiredService<ISocialGenerationRepository>();
        var mediaLeft = run.MediaLimitUsd > 0 ? run.MediaLimitUsd - await generations.UsedByPlanRunAsync(run.Id, CancellationToken.None) : 0;
        if (mediaLeft > 0)
        {
            var making = await AskAsync(services, principal, user.Id, run.Id, campaign.Id,
                SocialPlanRules.MediaRequest(campaign.Name, campaign.Id, run.DateFrom, run.DateTo, mediaLeft),
                limits with { Media = new ProtonPlanMedia(run.Id, run.MediaLimitUsd) }, token);
            cost += making.CostUsd;
            if (making.EndsRun || making.Status == SocialPlanCampaignStatus.Skipped)
            {
                return new Planned(making.Status, 0, cost, making.Error, null, making.EndsRun);
            }

            // a failed media step leaves the plan to the pictures there are
            media = SocialPlanRules.MediaNote(await WaitForMediaAsync(generations, run.Id, started, token));
        }

        var plan = await AskAsync(services, principal, user.Id, run.Id, campaign.Id,
            SocialPlanRules.Request(campaign.Name, campaign.Id, run.DateFrom, run.DateTo, media), limits, token);
        cost += plan.CostUsd;

        // what Proton scheduled stays scheduled, however the question ended
        var posts = await runs.PostsScheduledAsync(row.CampaignId, user.Id, started, clock.UtcNow, CancellationToken.None);
        return new Planned(plan.Status, posts, cost, plan.Error, plan.Reply, plan.EndsRun);
    }

    /// <summary>One question to Proton for a campaign, in the background, with the run's own limits.</summary>
    private async Task<Asked> AskAsync(
        IServiceProvider services, System.Security.Claims.ClaimsPrincipal principal, long userId, long runId, long campaignId,
        string text, ProtonQuestionLimits limits, CancellationToken token)
    {
        var agent = services.GetRequiredService<ProtonChatAgent>();
        ProtonQuestion question;
        try
        {
            question = await agent.PrepareBackgroundAsync(principal, userId, new AskProtonRequest { Text = text }, limits, token);
        }
        catch (AppException refused) when (refused.Code is ErrorCodes.ProtonBudgetUsed or ErrorCodes.ProtonAllowanceUsed or ErrorCodes.ProtonUnavailable)
        {
            return new Asked(SocialPlanCampaignStatus.Failed, null, 0, refused.Message, EndsRun: true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new Asked(SocialPlanCampaignStatus.Skipped, null, 0, Stopped);
        }
        catch (AppException refused)
        {
            return new Asked(SocialPlanCampaignStatus.Failed, null, 0, refused.Message);
        }

        await using (question)
        {
            try
            {
                var reply = (await agent.AnswerAsync(question, null, options.Value.SocialPlanning.TimeoutSeconds, token)).Reply;
                return new Asked(SocialPlanCampaignStatus.Done, reply, question.CostUsd ?? 0, null);
            }
            catch (AppException) when (token.IsCancellationRequested)
            {
                return new Asked(SocialPlanCampaignStatus.Skipped, null, question.CostUsd ?? 0, Stopped);
            }
            catch (AppException failed)
            {
                // the chat's "try again" wording doesn't fit a run nobody watches
                return new Asked(SocialPlanCampaignStatus.Failed, null, question.CostUsd ?? 0, failed.Code == ErrorCodes.ProtonUnavailable
                    ? "Proton couldn't finish planning this campaign: it ran out of time or the model didn't answer."
                    : failed.Message);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                logger.LogError(exception, "Planning run {RunId}: campaign {CampaignId} failed.", runId, campaignId);
                return new Asked(SocialPlanCampaignStatus.Failed, null, question.CostUsd ?? 0, "Proton couldn't plan this campaign.");
            }
        }
    }

    /// <summary>
    /// Waits, outside the model, until what was asked of Higgsfield for this campaign is made, up to
    /// <c>Proton:SocialPlanning:MediaWaitSeconds</c>; stopping the run ends the wait. Returns each job as it then stands.
    /// </summary>
    private async Task<IReadOnlyList<SocialPlanRules.MadeMedia>> WaitForMediaAsync(
        ISocialGenerationRepository generations, long runId, DateTime since, CancellationToken token)
    {
        var settings = options.Value.SocialPlanning;
        var until = clock.UtcNow.AddSeconds(settings.MediaWaitSeconds);
        var jobs = await generations.OfPlanRunAsync(runId, since, CancellationToken.None);
        while (jobs.Any(IsOpen) && clock.UtcNow < until && !token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(settings.MediaCheckSeconds), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            jobs = await generations.OfPlanRunAsync(runId, since, CancellationToken.None);
        }

        return jobs.Select(j => new SocialPlanRules.MadeMedia(
                SocialGenerationRules.Words(j.Kind),
                j.SourceAssetId,
                j.Status == SocialGenerationStatus.Done ? j.ResultAssetId : null,
                IsOpen(j) ? "still being made" : "it failed"))
            .ToList();

        static bool IsOpen(SocialGeneration job) => job.Status is SocialGenerationStatus.Queued or SocialGenerationStatus.Running;
    }
}
