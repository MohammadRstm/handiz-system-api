using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.Social.Implementation;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Higgsfield's spending and its monthly cap set from the app (docs/social-media.md, "Spending and the cap"). The tests of
/// this class share their rows, so each sets the cap it needs and follows its own people and jobs.
/// </summary>
public class HiggsfieldBudgetTests : IClassFixture<HiggsfieldApiFactory>
{
    private const string Generations = "/api/social/generations";
    private const string Budget = "/api/social/generations/budget";
    private const string Caps = "/api/social/generations/budget/caps";

    private readonly HiggsfieldApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public HiggsfieldBudgetTests(HiggsfieldApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        _social = new SocialTestSteps(api, _steps);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
        api.Meta.Reset();
        api.Higgsfield.Reset();
        api.Services.GetRequiredService<SocialGenerationSignal>().SendAfter = DateTime.MinValue;
    }

    private HttpClient Client => _steps.Client;

    private static string Name(AuthResponse who) => $"{who.User.FirstName} {who.User.LastName}".Trim();

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call, int status = 200)
    {
        var response = await call;
        ((int)response.StatusCode).ShouldBe(status, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private Task<HiggsfieldBudgetResponse> BudgetAsync(AuthResponse who) => OkAsync<HiggsfieldBudgetResponse>(Client.GetAsync(Budget, who.AccessToken));

    private Task<HiggsfieldBudgetResponse> SetCapAsync(AuthResponse who, decimal amountUsd, string? note = null)
        => OkAsync<HiggsfieldBudgetResponse>(Client.PostJsonAsync(Caps, new { amountUsd, note }, who.AccessToken), 201);

    private Task<SocialGenerationResponse> MakeAsync(AuthResponse who, object body)
        => OkAsync<SocialGenerationResponse>(Client.PostJsonAsync(Generations, body, who.AccessToken), 201);

    /// <summary>What the worker does on each look, until there is nothing left to do.</summary>
    private async Task RunAsync()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<ISocialGenerationRunner>();
        while (await runner.ProcessNextAsync())
        {
        }
    }

    /// <summary>A relit picture asked for, sent and made: charged its estimate.</summary>
    private async Task<SocialGenerationResponse> RelitAsync(AuthResponse who, long pictureId)
    {
        var job = await MakeAsync(who, new { kind = "relight", sourceAssetId = pictureId, preset = "dusk" });
        await RunAsync();
        _api.Higgsfield.Finish(_api.Higgsfield.Submitted[^1].Id, SocialTestSteps.Jpeg(1200, 800), video: false);
        await RunAsync();
        return job;
    }

    [Fact]
    public async Task The_page_shows_the_month_against_its_cap_what_is_being_made_and_where_it_went()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        await SetCapAsync(superAdmin, 50m);
        var pool = await _social.PictureAsync(staff, "pool.jpg");
        var before = await BudgetAsync(superAdmin);

        var made = await RelitAsync(staff, pool.Id);
        var waiting = await MakeAsync(staff, new { kind = "animate", sourceAssetId = pool.Id, preset = "orbit", durationSeconds = 5 });

        var b = await BudgetAsync(superAdmin);
        (b.Available, b.CapUsd, b.ConfiguredCapUsd).ShouldBe((true, 50m, 50m));
        b.Month.ShouldBe(new DateOnly(b.Month.Year, b.Month.Month, 1));
        // the relight was charged, the video still being made counts at its estimate
        (b.SpentUsd - before.SpentUsd).ShouldBe(0.05m);
        (b.MakingUsd - before.MakingUsd).ShouldBe(0.56m);
        b.UsedUsd.ShouldBe(b.SpentUsd + b.MakingUsd);
        b.RemainingUsd.ShouldBe(Math.Max(0, b.CapUsd - b.UsedUsd));
        (b.Jobs - before.Jobs).ShouldBe(2);

        var open = b.Making.Single(m => m.Id == waiting.Id);
        (open.Kind, open.Status, open.EstimateUsd, open.By, open.Source.Id, open.RequestedBy.Id)
            .ShouldBe((SocialGenerationKind.Animate, SocialGenerationStatus.Queued, 0.56m, SocialGenerationSource.ByHand, pool.Id, staff.User.Id));
        b.Making.ShouldNotContain(m => m.Id == made.Id);

        b.ByPerson.Single(p => p.UserId == staff.User.Id).ShouldBe(new HiggsfieldPersonSpendResponse(staff.User.Id, Name(staff), 2, 0, 0.61m));
        b.BySource.Select(s => s.By).ShouldBe([SocialGenerationSource.ByHand, SocialGenerationSource.Proton, SocialGenerationSource.PlanRun]);
        (b.ByKind.Single(k => k.Kind == SocialGenerationKind.Relight).UsedUsd
            - (before.ByKind.SingleOrDefault(k => k.Kind == SocialGenerationKind.Relight)?.UsedUsd ?? 0)).ShouldBe(0.05m);

        // the last 12 months, this one first, each with its cap
        b.Months.Count.ShouldBe(12);
        b.Months[0].ShouldBe(new HiggsfieldMonthResponse(b.Month, 50m, b.UsedUsd, b.Jobs));
        b.Months[1].Month.ShouldBe(b.Month.AddMonths(-1));
    }

    [Fact]
    public async Task A_cap_set_here_holds_every_new_job_and_is_kept_with_who_set_it()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var lobby = await _social.PictureAsync(staff, "lobby.jpg");
        var used = (await BudgetAsync(superAdmin)).UsedUsd;

        // room for one more relight ($0.05) and no more
        var cap = used + 0.08m;
        var set = await SetCapAsync(superAdmin, cap, "  Testing a tight month.  ");
        (set.CapUsd, set.ConfiguredCapUsd).ShouldBe((cap, 50m));
        set.Cap.ShouldNotBeNull();
        (set.Cap.AmountUsd, set.Cap.Month, set.Cap.Note, set.Cap.SetBy).ShouldBe((cap, set.Month, "Testing a tight month.", Name(superAdmin)));
        set.Caps[0].ShouldBe(set.Cap);

        // the Make window, the list and the cap check all read it
        var estimate = await OkAsync<SocialGenerationEstimateResponse>(Client.GetAsync($"{Generations}/estimate?kind=relight", staff.AccessToken));
        (estimate.Month.CapUsd, estimate.Fits).ShouldBe((cap, true));
        (await OkAsync<SocialGenerationsResponse>(Client.GetAsync(Generations, staff.AccessToken))).Month!.CapUsd.ShouldBe(cap);
        await MakeAsync(staff, new { kind = "relight", sourceAssetId = lobby.Id, preset = "night" });
        await (await Client.PostJsonAsync(Generations, new { kind = "relight", sourceAssetId = lobby.Id, preset = "rain" }, staff.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.SocialGenerationCapExceeded);

        // and so does what a "Plan with Proton" run may be given
        await using (var scope = _api.Services.CreateAsyncScope())
        {
            var left = await scope.ServiceProvider.GetRequiredService<ISocialGenerationService>().MonthLeftUsdAsync();
            left.ShouldBe(Math.Max(0, cap - (used + 0.05m)));
        }

        // a cap of 0 stops anything new; what is being made goes on
        var stopped = await SetCapAsync(superAdmin, 0m);
        (stopped.CapUsd, stopped.RemainingUsd, stopped.UsedPct).ShouldBe((0m, 0m, 100));
        stopped.Caps.Take(2).Select(c => c.AmountUsd).ShouldBe([0m, cap]);
        (await OkAsync<SocialGenerationEstimateResponse>(Client.GetAsync($"{Generations}/estimate?kind=relight", staff.AccessToken))).Fits.ShouldBeFalse();
        await RunAsync();
        _api.Higgsfield.Submitted.ShouldNotBeEmpty();

        await SetCapAsync(superAdmin, 50m);
    }

    [Fact]
    public async Task Only_holders_of_the_budget_permission_see_the_spending_or_set_the_cap()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var body = new { amountUsd = 20m };

        await (await Client.GetAsync(Budget)).ShouldFailWithAsync(401, ErrorCodes.Unauthenticated);
        // social media's own staff make media and see its prices, but not the company's spending page
        await (await Client.GetAsync(Budget, staff.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostJsonAsync(Caps, body, staff.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync(Budget, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostJsonAsync(Caps, body, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);

        var grant = await Client.PutJsonAsync(
            $"/api/users/{designAdmin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.HiggsfieldBudgetManage, action = "grant", reason = "Integration test" } } },
            superAdmin.AccessToken);
        grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());

        (await BudgetAsync(designAdmin)).ConfiguredCapUsd.ShouldBe(50m);
        var set = await SetCapAsync(designAdmin, 50m, "Back to the usual");
        set.Cap!.SetBy.ShouldBe(Name(designAdmin));

        async Task InvalidAsync(object request)
            => await (await Client.PostJsonAsync(Caps, request, superAdmin.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);

        await InvalidAsync(new { amountUsd = -1m });
        await InvalidAsync(new { amountUsd = 10_000.01m });
        await InvalidAsync(new { amountUsd = 12.345m });
        await InvalidAsync(new { amountUsd = 20m, note = new string('a', 201) });
        (await BudgetAsync(superAdmin)).CapUsd.ShouldBe(50m);
    }

    [Fact]
    public async Task What_Higgsfield_charged_is_the_company_overview_s_AI_media_line()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        await SetCapAsync(superAdmin, 50m);
        var terrace = await _social.PictureAsync(staff, "terrace.jpg");
        var before = await OkAsync<CompanyOverviewResponse>(Client.GetAsync("/api/company/overview", superAdmin.AccessToken));
        var monthBefore = (await OkAsync<List<CompanyMonthResponse>>(Client.GetAsync("/api/company/overview/monthly?months=2", superAdmin.AccessToken)))[^1];

        await RelitAsync(staff, terrace.Id);
        // still being made: not charged yet, so not an expense
        await MakeAsync(staff, new { kind = "relight", sourceAssetId = terrace.Id, preset = "overcast" });

        var after = await OkAsync<CompanyOverviewResponse>(Client.GetAsync("/api/company/overview", superAdmin.AccessToken));
        (after.AiMedia - before.AiMedia).ShouldBe(0.05m);
        after.Expenses.ShouldBe(
            after.Overhead + after.OneOffExpenses + after.FixedSalaries + after.PaidLeave + after.OvertimePremium + after.AdvanceWriteOffs
            + after.Advertising + after.AiMedia);
        after.NetProfit.ShouldBe(after.GrossProfit - after.Expenses);

        var month = (await OkAsync<List<CompanyMonthResponse>>(Client.GetAsync("/api/company/overview/monthly?months=2", superAdmin.AccessToken)))[^1];
        (month.AiMedia - monthBefore.AiMedia).ShouldBe(0.05m);
        month.NetProfit.ShouldBe(
            month.ProfitAfterOverhead - month.FixedSalaries - month.PaidLeave - month.OvertimePremium - month.AdvanceWriteOffs - month.Advertising - month.AiMedia);
    }
}
