using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Social.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.ContentStore.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Making media with Higgsfield, by hand (docs/social-media.md, "Made with Higgsfield"). A job is checked against the
/// month's cap under a lock and queued; <see cref="SocialGenerationRunner"/> sends it. Prices show only to those who
/// make media (<c>social:manage</c>, which super admins hold).
/// </summary>
public sealed class SocialGenerationService(
    ISocialGenerationRepository generations,
    ISocialRepository social,
    IHiggsfieldClient higgsfield,
    IContentStore store,
    IPermissionService permissions,
    ICurrentUser currentUser,
    SocialGenerationSignal signal,
    IMemoryCache cache,
    IUnitOfWork unitOfWork,
    IClock clock,
    IOptions<HiggsfieldOptions> options,
    IOptions<DemoOptions> demo) : ISocialGenerationService
{
    private const int ListSize = 50;

    /// <summary>How many months the spending page goes back, this one included.</summary>
    private const int HistoryMonths = 12;

    /// <summary>Higgsfield's prices change rarely; an hour keeps the Make window quick without showing an old price for long.</summary>
    private static readonly TimeSpan EstimateLifetime = TimeSpan.FromHours(1);

    /// <summary>
    /// Sent as the picture when only the price is asked: Higgsfield prices a request by its model and settings, never by
    /// its picture. The documentation domain, which never answers.
    /// </summary>
    private const string PricingPicture = "https://example.com/picture.jpg";

    private HiggsfieldOptions Settings => options.Value;

    public async Task<SocialGenerationEstimateResponse> EstimateAsync(SocialGenerationEstimateQuery query, CancellationToken cancellationToken = default)
    {
        RequireAvailable();
        var kind = query.Kind!.Value;
        if (SocialGenerationRules.IsVideo(kind) != query.DurationSeconds.HasValue)
        {
            throw new RequestValidationException(
                ErrorCodes.ValidationFailed, "durationSeconds", SocialGenerationRules.IsVideo(kind) ? "A video is 5 or 10 seconds long." : "Only a video has a length.");
        }

        var usd = await EstimateUsdAsync(kind, query.DurationSeconds, cancellationToken);
        var month = await MonthAsync(cancellationToken);
        return new SocialGenerationEstimateResponse(usd, month, SocialGenerationRules.Fits(month.UsedUsd, usd, month.CapUsd));
    }

    public Task<SocialGenerationResponse> CreateAsync(CreateSocialGenerationRequest request, CancellationToken cancellationToken = default)
        => CreateAsync(request, byProton: false, cancellationToken);

    public Task<SocialGenerationResponse> CreateAsync(CreateSocialGenerationRequest request, bool byProton, CancellationToken cancellationToken = default)
        => CreateAsync(request, byProton, null, cancellationToken);

    public Task<SocialGenerationResponse> CreateForPlanAsync(
        CreateSocialGenerationRequest request, long planRunId, decimal limitUsd, CancellationToken cancellationToken = default)
        => CreateAsync(request, byProton: true, (planRunId, limitUsd), cancellationToken);

    public async Task<decimal?> MonthLeftUsdAsync(CancellationToken cancellationToken = default)
    {
        if (!Available)
        {
            return null;
        }

        var month = await MonthAsync(cancellationToken);
        return Math.Max(0, month.CapUsd - month.UsedUsd);
    }

    /// <param name="planRun">The run it is made for, and what that run was given for media.</param>
    private async Task<SocialGenerationResponse> CreateAsync(
        CreateSocialGenerationRequest request, bool byProton, (long Id, decimal LimitUsd)? planRun, CancellationToken cancellationToken)
    {
        RequireAvailable();
        var kind = request.Kind!.Value;
        var preset = request.Preset.Trim();
        SocialGenerationRules.CheckChoice(kind, preset, request.DurationSeconds, request.SecondAssetId.HasValue, request.Prompt, request.Note)
            .ThrowIfDenied();
        await RequirePictureAsync(request.SourceAssetId, cancellationToken);
        if (request.SecondAssetId is { } secondId)
        {
            await RequirePictureAsync(secondId, cancellationToken);
        }

        var estimate = await EstimateUsdAsync(kind, request.DurationSeconds, cancellationToken);
        long id;
        await signal.Deciding.WaitAsync(cancellationToken);
        try
        {
            var used = await generations.UsedSinceAsync(MonthStart(), cancellationToken);
            SocialGenerationRules.CheckCap(used, estimate, await CapUsdAsync(cancellationToken)).ThrowIfDenied();
            if (planRun is { } run)
            {
                SocialGenerationRules.CheckRunLimit(await generations.UsedByPlanRunAsync(run.Id, cancellationToken), estimate, run.LimitUsd).ThrowIfDenied();
            }

            var generation = new SocialGeneration
            {
                SubmitKey = Guid.NewGuid(),
                Kind = kind,
                Status = SocialGenerationStatus.Queued,
                SourceAssetId = request.SourceAssetId,
                SecondAssetId = request.SecondAssetId,
                Preset = preset,
                DurationSeconds = request.DurationSeconds,
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                Prompt = preset == SocialGenerationRules.OwnPrompt ? request.Prompt!.Trim() : null,
                EndpointId = SocialGenerationRules.ModelFor(kind, Settings.VideoModel, Settings.EditModel),
                EstimateUsd = estimate,
                RequestedById = currentUser.Id,
                ByProton = byProton,
                PlanRunId = planRun?.Id,
                CreatedAt = clock.UtcNow,
            };
            generations.Add(generation);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            id = generation.Id;
        }
        finally
        {
            signal.Deciding.Release();
        }

        signal.Wake();
        return await GetAsync(id, cancellationToken);
    }

    public async Task<SocialGenerationsResponse> ListAsync(CancellationToken cancellationToken = default)
    {
        var seesPrices = await SeesPricesAsync(cancellationToken);
        var rows = await generations.ListAsync(ListSize, cancellationToken);
        return new SocialGenerationsResponse(
            rows.Select(r => ToResponse(r, seesPrices)).ToList(),
            Available,
            seesPrices,
            seesPrices ? await MonthAsync(cancellationToken) : null,
            Enum.GetValues<SocialGenerationKind>()
                .Select(k => new SocialGenerationKindResponse(
                    k, SocialGenerationRules.IsVideo(k), SocialGenerationRules.TakesTwoPictures(k), SocialGenerationRules.PresetsOf(k)))
                .ToList(),
            SocialGenerationRules.Durations);
    }

    public async Task<SocialGenerationResponse> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        var row = await generations.GetRowAsync(id, cancellationToken) ?? throw new NotFoundException("That isn't being made.");
        return ToResponse(row, await SeesPricesAsync(cancellationToken));
    }

    /// <summary>Whether Higgsfield can be used: switched on, never on the demo server, and with file storage to keep what it makes.</summary>
    private bool Available => Settings.Enabled && !demo.Value.Enabled && store.IsAvailable;

    private void RequireAvailable()
    {
        if (!Available)
        {
            throw new ServiceUnavailableException(
                ErrorCodes.SocialGenerationUnavailable,
                demo.Value.Enabled
                    ? "Making media with Higgsfield is switched off on the demo."
                    : "Making media with Higgsfield isn't set up on this server yet. Ask the developer to configure it.");
        }
    }

    /// <summary>A picture Higgsfield can be sent: in the library, a picture rather than a video, prepared and still in storage.</summary>
    private async Task RequirePictureAsync(long assetId, CancellationToken cancellationToken)
    {
        var asset = await social.GetAssetAsync(assetId, cancellationToken: cancellationToken) ?? throw new NotFoundException("Library item not found.");
        var problem = asset switch
        {
            { Kind: SocialAssetKind.Video } => $"{asset.Name} is a video. Higgsfield makes media from pictures.",
            { Status: SocialAssetStatus.Processing } => $"{asset.Name} is still being prepared. Try again in a moment.",
            { Status: SocialAssetStatus.Failed } => $"{asset.Name} couldn't be read, so it can't be sent.",
            { WorkingKey: null } or { FilesDeletedAt: not null } => $"{asset.Name}'s file is no longer in storage.",
            _ => null,
        };
        if (problem is not null)
        {
            throw new BusinessRuleException(ErrorCodes.SocialGenerationSourceNotReady, problem);
        }
    }

    /// <summary>Higgsfield's price for a kind and length, kept an hour.</summary>
    private async Task<decimal> EstimateUsdAsync(SocialGenerationKind kind, int? durationSeconds, CancellationToken cancellationToken)
    {
        var model = SocialGenerationRules.ModelFor(kind, Settings.VideoModel, Settings.EditModel);
        var key = $"social-generation-estimate:{model}:{kind}:{durationSeconds}";
        if (cache.TryGetValue(key, out decimal usd))
        {
            return usd;
        }

        var second = SocialGenerationRules.TakesTwoPictures(kind) ? PricingPicture : null;
        var request = SocialGenerationRules.Request(
            kind, SocialGenerationRules.PresetsOf(kind)[0], durationSeconds, null, PricingPicture, second, 1080, 1350, model);
        try
        {
            usd = await higgsfield.EstimateAsync(request, cancellationToken);
        }
        catch (HiggsfieldRefusedException refused)
        {
            throw new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, refused.Message);
        }
        catch (HiggsfieldBusyException)
        {
            throw new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, "Higgsfield is busy just now. Try again in a minute.");
        }

        cache.Set(key, usd, EstimateLifetime);
        return usd;
    }

    public async Task<HiggsfieldBudgetResponse> BudgetAsync(CancellationToken cancellationToken = default)
    {
        var month = ThisMonth();
        var months = Enumerable.Range(0, HistoryMonths).Select(i => month.AddMonths(-i)).ToList();
        var jobs = (await generations.SpendSinceAsync(clock.CompanyDayStartUtc(months[^1]), cancellationToken)).Select(ToSpend).ToList();
        var caps = await generations.CapsAsync(cancellationToken);
        var settings = caps.Select(c => new SocialGenerationCapSetting(c.Id, c.Month, c.AmountUsd)).ToList();
        var capUsd = SocialGenerationSpending.CapOf(month, settings, Settings.MonthlyCapUsd);
        var inForce = caps.FirstOrDefault(c => c.Month <= month);
        var thisMonth = jobs.Where(j => j.Month == month).ToList();
        var spent = thisMonth.Where(j => !SocialGenerationSpending.IsOpen(j.Status)).Sum(j => j.CostUsd);
        var making = thisMonth.Where(j => SocialGenerationSpending.IsOpen(j.Status)).Sum(j => j.EstimateUsd);
        var used = spent + making;
        var runs = SocialGenerationSpending.ByPlanRun(thisMonth);
        var runInfo = (await generations.PlanRunsAsync(runs.Select(r => r.RunId).ToList(), cancellationToken)).ToDictionary(r => r.Id);

        return new HiggsfieldBudgetResponse(
            month,
            Available,
            capUsd,
            Settings.MonthlyCapUsd,
            inForce is null ? null : ToResponse(inForce),
            Usd(spent),
            Usd(making),
            Usd(used),
            Usd(SocialGenerationSpending.Remaining(used, capUsd)),
            SocialGenerationSpending.UsedPct(used, capUsd),
            thisMonth.Count,
            thisMonth.Count(j => j.Status is SocialGenerationStatus.Failed or SocialGenerationStatus.Refused),
            (await generations.OpenAsync(cancellationToken)).Select(ToMaking).ToList(),
            SocialGenerationSpending.ByMonth(months, jobs, settings, Settings.MonthlyCapUsd)
                .Select(m => new HiggsfieldMonthResponse(m.Month, m.CapUsd, Usd(m.Total.UsedUsd), m.Total.Jobs))
                .ToList(),
            SocialGenerationSpending.ByKind(thisMonth).Select(k => new HiggsfieldKindSpendResponse(k.Kind, k.Total.Jobs, Usd(k.Total.UsedUsd))).ToList(),
            SocialGenerationSpending.ByPerson(thisMonth)
                .Select(p => new HiggsfieldPersonSpendResponse(p.UserId, p.Name, p.Total.Jobs, p.ByProton, Usd(p.Total.UsedUsd)))
                .ToList(),
            SocialGenerationSpending.BySource(thisMonth).Select(s => new HiggsfieldSourceSpendResponse(s.Source, s.Total.Jobs, Usd(s.Total.UsedUsd))).ToList(),
            runs.Where(r => runInfo.ContainsKey(r.RunId)).Select(r => ToResponse(runInfo[r.RunId], r.Total)).ToList(),
            caps.Select(ToResponse).ToList());
    }

    /// <summary>
    /// Sets the cap from this month on. It is kept, never edited, so each month's cap can be explained, and it applies to
    /// every job decided after it: what is already queued or being made goes on.
    /// </summary>
    public async Task<HiggsfieldBudgetResponse> SetCapAsync(long setById, SetHiggsfieldCapRequest request, CancellationToken cancellationToken = default)
    {
        await signal.Deciding.WaitAsync(cancellationToken);
        try
        {
            generations.AddCap(new SocialGenerationCap
            {
                Month = ThisMonth(),
                AmountUsd = request.AmountUsd,
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                SetById = setById,
                SetAt = clock.UtcNow,
            });
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            signal.Deciding.Release();
        }

        return await BudgetAsync(cancellationToken);
    }

    private DateOnly ThisMonth()
    {
        var today = clock.CompanyToday;
        return new DateOnly(today.Year, today.Month, 1);
    }

    private DateTime MonthStart() => clock.CompanyDayStartUtc(ThisMonth());

    /// <summary>This month's cap: the newest one set from this month or before, else the server's own.</summary>
    private async Task<decimal> CapUsdAsync(CancellationToken cancellationToken)
        => await generations.CapOfAsync(ThisMonth(), cancellationToken) ?? Settings.MonthlyCapUsd;

    private async Task<SocialGenerationMonthResponse> MonthAsync(CancellationToken cancellationToken)
        => new(await generations.UsedSinceAsync(MonthStart(), cancellationToken), await CapUsdAsync(cancellationToken));

    /// <summary>A job's prices are kept to 6 places; sums are shown to 4, as Proton's are, since a picture can cost cents.</summary>
    private static decimal Usd(decimal usd) => Math.Round(usd, 4);

    private SocialGenerationSpend ToSpend(SocialGenerationSpendRow row)
    {
        var day = clock.ToCompanyDate(row.CreatedAt);
        return new SocialGenerationSpend(
            row.Id, row.Kind, row.Status, row.RequestedById, row.RequesterName, row.ByProton, row.PlanRunId,
            new DateOnly(day.Year, day.Month, 1), row.EstimateUsd, row.CostUsd);
    }

    private static HiggsfieldCapResponse ToResponse(SocialGenerationCapRow cap)
        => new(cap.Id, cap.Month, cap.AmountUsd, cap.Note, cap.SetBy, cap.SetAt);

    private static HiggsfieldPlanRunSpendResponse ToResponse(SocialPlanRunSummary run, SpendTotal total)
        => new(
            run.Id, new PersonRefResponse(run.StartedById, run.StartedBy), run.Status, run.From, run.To, run.CreatedAt, run.MediaLimitUsd,
            Usd(total.UsedUsd), total.Jobs);

    private static HiggsfieldMakingResponse ToMaking(SocialGenerationRow row)
    {
        var g = row.Generation;
        return new HiggsfieldMakingResponse(
            g.Id,
            g.Kind,
            g.Status,
            g.Preset,
            g.DurationSeconds,
            new SocialGenerationPictureResponse(g.SourceAssetId, row.SourceName),
            new PersonRefResponse(g.RequestedById, row.RequesterName ?? string.Empty),
            SocialGenerationSpending.SourceOf(g.ByProton, g.PlanRunId),
            g.PlanRunId,
            g.CreatedAt,
            g.EstimateUsd);
    }

    private async Task<bool> SeesPricesAsync(CancellationToken cancellationToken)
        => (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Has(PermissionCodes.SocialManage);

    private static SocialGenerationResponse ToResponse(SocialGenerationRow row, bool seesPrices)
    {
        var g = row.Generation;
        return new SocialGenerationResponse(
            g.Id,
            g.Kind,
            g.Status,
            new SocialGenerationPictureResponse(g.SourceAssetId, row.SourceName),
            g.SecondAssetId is { } second ? new SocialGenerationPictureResponse(second, row.SecondName ?? string.Empty) : null,
            g.Preset,
            g.DurationSeconds,
            g.Note,
            g.Prompt,
            g.ResultAssetId,
            g.Error,
            new PersonRefResponse(g.RequestedById, row.RequesterName ?? string.Empty),
            g.ByProton,
            g.CreatedAt,
            g.FinishedAt,
            seesPrices ? g.EstimateUsd : null,
            seesPrices ? g.CostUsd : null);
    }
}
