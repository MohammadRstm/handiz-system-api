using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.Social.Implementation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The publishing API with Higgsfield switched on, answered by <see cref="ApiFactory.Higgsfield"/>. Its worker is off:
/// each test runs it by hand.
/// </summary>
public class HiggsfieldApiFactory : SocialPublishingApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Social:Higgsfield:Enabled", "true");
        builder.UseSetting("Social:Higgsfield:KeyId", "not-a-real-key");
        builder.UseSetting("Social:Higgsfield:KeySecret", "not a real secret");
    }
}

/// <summary>Media made with Higgsfield, and the AI label it brings (docs/social-media.md, "Made with Higgsfield").</summary>
public class SocialGenerationsTests : IClassFixture<HiggsfieldApiFactory>
{
    private const string Generations = "/api/social/generations";
    private const string Posts = "/api/social/posts";

    private readonly HiggsfieldApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public SocialGenerationsTests(HiggsfieldApiFactory api)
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

    private FakeHiggsfield Higgsfield => _api.Higgsfield;

    /// <summary>The start of an MP4 file: what the runner checks a video by.</summary>
    private static readonly byte[] Mp4 = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0, 0, 0, 0, .. new byte[256]];

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call, int status = 200)
    {
        var response = await call;
        ((int)response.StatusCode).ShouldBe(status, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private Task<SocialGenerationResponse> MakeAsync(AuthResponse who, object body)
        => OkAsync<SocialGenerationResponse>(Client.PostJsonAsync(Generations, body, who.AccessToken), 201);

    private Task<SocialGenerationResponse> GetAsync(AuthResponse who, long id)
        => OkAsync<SocialGenerationResponse>(Client.GetAsync($"{Generations}/{id}", who.AccessToken));

    private async Task<SocialAssetResponse> AssetAsync(AuthResponse who, long id)
        => (await OkAsync<SocialAssetDetailResponse>(Client.GetAsync($"/api/social/assets/{id}", who.AccessToken))).Asset;

    /// <summary>What the worker does on each look, until there is nothing left to do.</summary>
    private async Task RunAsync()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<ISocialGenerationRunner>();
        while (await runner.ProcessNextAsync())
        {
        }
    }

    /// <summary>The request Higgsfield was sent for a job, found by the order it was sent in.</summary>
    private FakeHiggsfieldRequest SentLast() => Higgsfield.Submitted[^1];

    /// <summary>A picture relit by Higgsfield and prepared in the library, ready to go in a post.</summary>
    private async Task<SocialAssetResponse> RelitAsync(AuthResponse who, SocialAssetResponse source)
    {
        var job = await MakeAsync(who, new { kind = "relight", sourceAssetId = source.Id, preset = "dusk" });
        await RunAsync();
        Higgsfield.Finish(SentLast().Id, SocialTestSteps.Jpeg(1200, 800), video: false);
        await RunAsync();
        await _social.PrepareAllAsync();
        var done = await GetAsync(who, job.Id);
        done.Status.ShouldBe(SocialGenerationStatus.Done);
        return await AssetAsync(who, done.ResultAssetId!.Value);
    }

    private async Task<List<NotificationResponse>> ToldAsync(AuthResponse person, long jobId)
        => (await OkAsync<PagedResponse<NotificationResponse>>(Client.GetAsync("/api/notifications?pageSize=100", person.AccessToken))).Items
            .Where(n => n.Kind == NotificationKinds.SocialGenerationDone && n.SubjectId == jobId).ToList();

    [Fact]
    public async Task A_picture_is_relit_and_lands_in_the_library_made_from_its_source()
    {
        var (_, staff) = await _social.PeopleAsync();
        var lobby = await _social.PictureAsync(staff, "lobby.jpg");

        var estimate = await OkAsync<SocialGenerationEstimateResponse>(Client.GetAsync($"{Generations}/estimate?kind=relight", staff.AccessToken));
        (estimate.Usd, estimate.Fits, estimate.Month.CapUsd).ShouldBe((0.05m, true, 50m));

        var job = await MakeAsync(staff, new { kind = "relight", sourceAssetId = lobby.Id, preset = "golden_hour", note = "  Warm light on the stone.  " });
        (job.Status, job.Kind, job.Source.Id, job.Note, job.EstimateUsd, job.CostUsd).ShouldBe(
            (SocialGenerationStatus.Queued, SocialGenerationKind.Relight, lobby.Id, "Warm light on the stone.", 0.05m, 0m));
        job.RequestedBy.Id.ShouldBe(staff.User.Id);

        await RunAsync();

        var sent = Higgsfield.Submitted.ShouldHaveSingleItem();
        sent.Request.EndpointId.ShouldBe(_api.Services.GetRequiredService<IOptions<HiggsfieldOptions>>().Value.EditModel);
        var prompt = sent.Request.Body["prompt"]!.GetValue<string>();
        prompt.ShouldContain(SocialGenerationRules.KeepTheBuilding);
        prompt.ShouldEndWith("Also: Warm light on the stone.");
        sent.Request.Body["image_urls"]!.AsArray().ShouldHaveSingleItem()!.GetValue<string>()
            .ShouldStartWith($"{SocialPublishingApiFactory.PublicAddress}/api/content-store/objects/");
        (sent.Request.Body["aspect_ratio"]!.GetValue<string>(), sent.Request.Body["resolution"]!.GetValue<string>()).ShouldBe(("3:2", "2k"));
        (await GetAsync(staff, job.Id)).Status.ShouldBe(SocialGenerationStatus.Running);

        // still being made: nothing changes on the next look
        await RunAsync();
        (await GetAsync(staff, job.Id)).Status.ShouldBe(SocialGenerationStatus.Running);

        Higgsfield.Finish(sent.Id, SocialTestSteps.Jpeg(1500, 1000), video: false);
        await RunAsync();

        var done = await GetAsync(staff, job.Id);
        (done.Status, done.CostUsd, done.Error).ShouldBe((SocialGenerationStatus.Done, 0.05m, null));
        Higgsfield.Deleted.ShouldBe([sent.Id]);
        var made = await AssetAsync(staff, done.ResultAssetId!.Value);
        (made.Kind, made.Status, made.Name).ShouldBe((SocialAssetKind.Photo, SocialAssetStatus.Processing, "lobby (golden hour)"));

        await _social.PrepareAllAsync();

        made = await AssetAsync(staff, made.Id);
        made.Status.ShouldBe(SocialAssetStatus.Ready);
        made.MadeFrom.ShouldNotBeNull();
        (made.MadeFrom.GenerationId, made.MadeFrom.Kind, made.MadeFrom.Preset, made.MadeFrom.Source.Id, made.MadeFrom.ByProton)
            .ShouldBe((job.Id, SocialGenerationKind.Relight, "golden_hour", lobby.Id, false));
        made.MadeFrom.SourceThumbnailUrl.ShouldNotBeNull();

        var told = (await ToldAsync(staff, job.Id)).ShouldHaveSingleItem();
        told.Payload!.Value.GetProperty("status").GetString().ShouldBe("done");
        told.Payload!.Value.GetProperty("name").GetString().ShouldBe("lobby");

        var listed = await OkAsync<SocialGenerationsResponse>(Client.GetAsync(Generations, staff.AccessToken));
        (listed.Available, listed.CanMake).ShouldBe((true, true));
        listed.Month.ShouldNotBeNull().UsedUsd.ShouldBeGreaterThanOrEqualTo(0.05m);
        listed.Items.ShouldContain(i => i.Id == job.Id && i.ResultAssetId == made.Id);
        listed.Kinds.Single(k => k.Kind == SocialGenerationKind.Transition).TakesTwoPictures.ShouldBeTrue();
        listed.Durations.ShouldBe([5, 10]);
    }

    [Fact]
    public async Task A_transition_is_sent_with_both_pictures_and_its_length_and_comes_back_a_video()
    {
        var (_, staff) = await _social.PeopleAsync();
        var render = await _social.PictureAsync(staff, "render.jpg", 2000, 2500);
        var built = await _social.PictureAsync(staff, "built.jpg", 2000, 2500);

        var estimate = await OkAsync<SocialGenerationEstimateResponse>(
            Client.GetAsync($"{Generations}/estimate?kind=transition&durationSeconds=5", staff.AccessToken));
        estimate.Usd.ShouldBe(0.56m);

        var job = await MakeAsync(staff, new { kind = "transition", sourceAssetId = render.Id, secondAssetId = built.Id, preset = "smooth", durationSeconds = 5 });
        job.Second!.Id.ShouldBe(built.Id);
        await RunAsync();

        var body = SentLast().Request.Body;
        (body["duration"]!.GetValue<int>(), body["sound"]!.GetValue<string>()).ShouldBe((5, "off"));
        body["image_url"]!.GetValue<string>().ShouldNotBe(body["last_image_url"]!.GetValue<string>());
        body["prompt"]!.GetValue<string>().ShouldContain(SocialGenerationRules.KeepInMotion);

        Higgsfield.Finish(SentLast().Id, Mp4, video: true);
        await RunAsync();

        var done = await GetAsync(staff, job.Id);
        (done.Status, done.CostUsd).ShouldBe((SocialGenerationStatus.Done, 0.56m));
        var made = await AssetAsync(staff, done.ResultAssetId!.Value);
        (made.Kind, made.Name).ShouldBe((SocialAssetKind.Video, "render (transition)"));
    }

    [Fact]
    public async Task What_fails_or_is_refused_costs_nothing_and_adds_nothing()
    {
        var (_, staff) = await _social.PeopleAsync();
        var pool = await _social.PictureAsync(staff, "pool.jpg");

        var failed = await MakeAsync(staff, new { kind = "animate", sourceAssetId = pool.Id, preset = "push_in", durationSeconds = 5 });
        await RunAsync();
        var failedRequest = SentLast().Id;
        var refused = await MakeAsync(staff, new { kind = "stage", sourceAssetId = pool.Id, preset = "warm_minimal" });
        await RunAsync();
        var refusedRequest = SentLast().Id;

        Higgsfield.Jobs[failedRequest] = new HiggsfieldJob("failed", null, "out of memory");
        Higgsfield.Jobs[refusedRequest] = new HiggsfieldJob("nsfw", null, null);
        await RunAsync();

        var one = await GetAsync(staff, failed.Id);
        (one.Status, one.CostUsd, one.ResultAssetId).ShouldBe((SocialGenerationStatus.Failed, 0m, null));
        one.Error.ShouldBe("Higgsfield couldn't make it: out of memory. Nothing was charged.");
        var two = await GetAsync(staff, refused.Id);
        (two.Status, two.CostUsd, two.ResultAssetId).ShouldBe((SocialGenerationStatus.Refused, 0m, null));
        Higgsfield.Deleted.ShouldBe([failedRequest, refusedRequest], ignoreOrder: true);
        (await ToldAsync(staff, refused.Id)).ShouldHaveSingleItem().Payload!.Value.GetProperty("status").GetString().ShouldBe("refused");
    }

    [Fact]
    public async Task A_busy_Higgsfield_keeps_the_job_waiting_and_a_refusal_ends_it()
    {
        var (_, staff) = await _social.PeopleAsync();
        var stairs = await _social.PictureAsync(staff, "stairs.jpg");

        var waiting = await MakeAsync(staff, new { kind = "relight", sourceAssetId = stairs.Id, preset = "night" });
        Higgsfield.Busy = true;
        await RunAsync();
        (await GetAsync(staff, waiting.Id)).Status.ShouldBe(SocialGenerationStatus.Queued);
        _api.Services.GetRequiredService<SocialGenerationSignal>().SendAfter.ShouldBeGreaterThan(DateTime.UtcNow);

        // Higgsfield is free again, but its wait isn't over: nothing is sent before it is
        Higgsfield.Busy = false;
        await RunAsync();
        Higgsfield.Submitted.ShouldBeEmpty();

        _api.Services.GetRequiredService<SocialGenerationSignal>().SendAfter = DateTime.MinValue;
        Higgsfield.Refuses = "Higgsfield's balance is empty.";
        await RunAsync();
        var ended = await GetAsync(staff, waiting.Id);
        (ended.Status, ended.CostUsd, ended.Error).ShouldBe((SocialGenerationStatus.Failed, 0m, "Higgsfield's balance is empty."));
    }

    [Fact]
    public async Task Higgsfield_out_of_reach_or_the_month_spent_refuses_a_new_job()
    {
        var (_, staff) = await _social.PeopleAsync();
        var facade = await _social.PictureAsync(staff, "facade.jpg");

        Higgsfield.UsdPerVideoSecond = 6m;
        var estimate = await OkAsync<SocialGenerationEstimateResponse>(
            Client.GetAsync($"{Generations}/estimate?kind=animate&durationSeconds=10", staff.AccessToken));
        (estimate.Usd, estimate.Fits).ShouldBe((60m, false));
        await (await Client.PostJsonAsync(
                Generations, new { kind = "animate", sourceAssetId = facade.Id, preset = "orbit", durationSeconds = 10 }, staff.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.SocialGenerationCapExceeded);

        Higgsfield.Down = true;
        await (await Client.GetAsync($"{Generations}/estimate?kind=stage", staff.AccessToken)).ShouldFailWithAsync(503, ErrorCodes.SocialGenerationUnavailable);
        Higgsfield.Submitted.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_choice_that_doesnt_fit_its_recipe_or_a_picture_not_ready_is_refused()
    {
        var (_, staff) = await _social.PeopleAsync();
        var ready = await _social.PictureAsync(staff, "ready.jpg");
        var waiting = await _social.UploadAsync(staff, "waiting.jpg", SocialTestSteps.Jpeg(300, 200));

        async Task RefusedAsync(object body, int status, string code)
            => await (await Client.PostJsonAsync(Generations, body, staff.AccessToken)).ShouldFailWithAsync(status, code);

        await RefusedAsync(new { kind = "relight", sourceAssetId = ready.Id, preset = "orbit" }, 400, ErrorCodes.ValidationFailed);
        await RefusedAsync(new { kind = "animate", sourceAssetId = ready.Id, preset = "orbit" }, 400, ErrorCodes.ValidationFailed);
        await RefusedAsync(new { kind = "animate", sourceAssetId = ready.Id, preset = "orbit", durationSeconds = 7 }, 400, ErrorCodes.ValidationFailed);
        await RefusedAsync(new { kind = "transition", sourceAssetId = ready.Id, preset = "smooth", durationSeconds = 5 }, 400, ErrorCodes.ValidationFailed);
        await RefusedAsync(new { kind = "relight", sourceAssetId = ready.Id, secondAssetId = ready.Id, preset = "dusk" }, 400, ErrorCodes.ValidationFailed);
        await RefusedAsync(new { kind = "relight", sourceAssetId = ready.Id, preset = "dusk", note = new string('a', 301) }, 400, ErrorCodes.ValidationFailed);
        await RefusedAsync(new { kind = "relight", sourceAssetId = waiting.Id, preset = "dusk" }, 422, ErrorCodes.SocialGenerationSourceNotReady);
        await RefusedAsync(new { kind = "relight", sourceAssetId = long.MaxValue, preset = "dusk" }, 404, ErrorCodes.NotFound);
        Higgsfield.Estimates.ShouldBe(0);
    }

    [Fact]
    public async Task A_prompt_of_one_s_own_is_sent_with_the_building_kept_and_is_never_saved_by_itself()
    {
        var (_, staff) = await _social.PeopleAsync();
        var garden = await _social.PictureAsync(staff, "garden.jpg");
        var own = $"A slow drone rise over the garden wall {Guid.NewGuid():N}.";

        var job = await MakeAsync(staff, new { kind = "animate", sourceAssetId = garden.Id, preset = "own", prompt = $"  {own}  ", durationSeconds = 5 });
        (job.Preset, job.Prompt, job.Note).ShouldBe(("own", own, null));

        await RunAsync();
        var prompt = SentLast().Request.Body["prompt"]!.GetValue<string>();
        prompt.ShouldStartWith(own);
        prompt.ShouldContain(SocialGenerationRules.KeepInMotion);
        prompt.ShouldEndWith("No people, no text, no logos.");

        // nothing is saved unless someone saves it
        var saved = await OkAsync<List<SocialPromptResponse>>(Client.GetAsync("/api/social/prompts?kind=animate", staff.AccessToken));
        saved.ShouldNotContain(p => p.Text == own);

        async Task RefusedAsync(object body, string field)
        {
            var refused = await (await Client.PostJsonAsync(Generations, body, staff.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
            refused.Errors.ShouldNotBeNull().ShouldContainKey(field);
        }

        await RefusedAsync(new { kind = "relight", sourceAssetId = garden.Id, preset = "own" }, "prompt");
        await RefusedAsync(new { kind = "relight", sourceAssetId = garden.Id, preset = "dusk", prompt = "Moonlight." }, "prompt");
        await RefusedAsync(new { kind = "relight", sourceAssetId = garden.Id, preset = "own", prompt = "Moonlight.", note = "And stars." }, "note");
        await RefusedAsync(new { kind = "relight", sourceAssetId = garden.Id, preset = "own", prompt = new string('a', 1001) }, "prompt");
    }

    [Fact]
    public async Task Saved_prompts_are_kept_by_name_for_each_recipe_and_a_job_keeps_the_text_it_was_sent()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var pool = await _social.PictureAsync(staff, "pool.jpg");
        var name = $"Moonlit pool {Guid.NewGuid():N}"[..40];
        const string Prompts = "/api/social/prompts";

        var saved = await OkAsync<SocialPromptResponse>(Client.PostJsonAsync(Prompts,
            new { kind = "relight", name = $"  {name}  ", text = "  Moonlight, the pool lit from below.  " }, staff.AccessToken), 201);
        (saved.Kind, saved.Name, saved.Text, saved.CreatedBy.Id, saved.UpdatedAt).ShouldBe(
            (SocialGenerationKind.Relight, name, "Moonlight, the pool lit from below.", staff.User.Id, null));

        // a name is taken within its recipe, whatever its case, and free in another
        await (await Client.PostJsonAsync(Prompts, new { kind = "relight", name = name.ToUpperInvariant(), text = "Other." }, staff.AccessToken))
            .ShouldFailWithAsync(409, ErrorCodes.SocialPromptNameTaken);
        var staging = await OkAsync<SocialPromptResponse>(Client.PostJsonAsync(Prompts, new { kind = "stage", name, text = "Japandi, oak and linen." }, staff.AccessToken), 201);

        var relights = await OkAsync<List<SocialPromptResponse>>(Client.GetAsync($"{Prompts}?kind=relight", staff.AccessToken));
        relights.ShouldContain(p => p.Id == saved.Id);
        relights.ShouldNotContain(p => p.Id == staging.Id);

        // a job made from it keeps the text it was sent, whatever happens to the saved prompt later
        var job = await MakeAsync(staff, new { kind = "relight", sourceAssetId = pool.Id, preset = "own", prompt = saved.Text });
        // renamed, even to a name another recipe uses
        var changed = await OkAsync<SocialPromptResponse>(Client.PutJsonAsync($"{Prompts}/{saved.Id}", new { name = staging.Name, text = "Moonlight and mist." }, staff.AccessToken));
        (changed.Kind, changed.Text, changed.UpdatedAt.HasValue).ShouldBe((SocialGenerationKind.Relight, "Moonlight and mist.", true));
        (await GetAsync(staff, job.Id)).Prompt.ShouldBe("Moonlight, the pool lit from below.");

        // everyone in social media sees them; only those who make media change them
        await (await Client.GetAsync(Prompts, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        var grant = await Client.PutJsonAsync(
            $"/api/users/{designAdmin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.SocialView, action = "grant", reason = "Integration test" } } },
            superAdmin.AccessToken);
        grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());
        (await OkAsync<List<SocialPromptResponse>>(Client.GetAsync(Prompts, designAdmin.AccessToken))).ShouldContain(p => p.Id == saved.Id);
        await (await Client.PostJsonAsync(Prompts, new { kind = "relight", name = "Mine", text = "Mine." }, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PutJsonAsync($"{Prompts}/{saved.Id}", new { name = "Mine", text = "Mine." }, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.DeleteAsync($"{Prompts}/{saved.Id}", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);

        // what it needs
        await (await Client.PostJsonAsync(Prompts, new { name = "No recipe", text = "x" }, staff.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await Client.PostJsonAsync(Prompts, new { kind = "relight", name = " ", text = "x" }, staff.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await Client.PostJsonAsync(Prompts, new { kind = "relight", name = "Long", text = new string('a', 1001) }, staff.AccessToken))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);

        // a super admin deletes any of them; the job still has its text
        (await Client.DeleteAsync($"{Prompts}/{saved.Id}", superAdmin.AccessToken)).StatusCode.ShouldBe(System.Net.HttpStatusCode.NoContent);
        await (await Client.DeleteAsync($"{Prompts}/{saved.Id}", staff.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        (await GetAsync(staff, job.Id)).Prompt.ShouldBe("Moonlight, the pool lit from below.");
        (await Client.DeleteAsync($"{Prompts}/{staging.Id}", staff.AccessToken)).StatusCode.ShouldBe(System.Net.HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Only_those_who_manage_the_area_make_media_and_see_its_prices()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var pool = await _social.PictureAsync(staff, "pool.jpg");
        var job = await MakeAsync(staff, new { kind = "relight", sourceAssetId = pool.Id, preset = "overcast" });
        var body = new { kind = "relight", sourceAssetId = pool.Id, preset = "rain" };

        await (await Client.GetAsync(Generations)).ShouldFailWithAsync(401, ErrorCodes.Unauthenticated);
        await (await Client.GetAsync(Generations, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostJsonAsync(Generations, body, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);

        var grant = await Client.PutJsonAsync(
            $"/api/users/{designAdmin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.SocialView, action = "grant", reason = "Integration test" } } },
            superAdmin.AccessToken);
        grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());

        var seen = await OkAsync<SocialGenerationsResponse>(Client.GetAsync(Generations, designAdmin.AccessToken));
        (seen.CanMake, seen.Month).ShouldBe((false, null));
        var item = seen.Items.Single(i => i.Id == job.Id);
        (item.EstimateUsd, item.CostUsd).ShouldBe((null, null));
        (await GetAsync(designAdmin, job.Id)).EstimateUsd.ShouldBeNull();
        await (await Client.GetAsync($"{Generations}/estimate?kind=relight", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostJsonAsync(Generations, body, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);

        // super admins hold every permission, so they see every price
        (await GetAsync(superAdmin, job.Id)).EstimateUsd.ShouldBe(0.05m);
    }

    [Fact]
    public async Task Made_media_carries_the_AI_label_to_Instagram_and_only_on_the_carousel_itself()
    {
        var s = await ReadyAsync();
        var plain = await _social.PictureAsync(s.Staff, "plain.jpg");
        var made = await RelitAsync(s.Staff, await _social.PictureAsync(s.Staff, "terrace.jpg"));

        var draft = await CreateAsync(s.Staff, Body("Two views", [plain.Id, made.Id], s.Instagram));
        (draft.AiLabel.On, draft.AiLabel.Automatic, draft.AiLabel.SetBy).ShouldBe((true, true, null));
        draft.Warnings.ShouldNotContain(SocialPostRules.AiLabelOffWarning);
        draft.Media.Single(m => m.AssetId == made.Id).MadeFrom.ShouldNotBeNull().Kind.ShouldBe(SocialGenerationKind.Relight);
        draft.Media.Single(m => m.AssetId == plain.Id).MadeFrom.ShouldBeNull();

        await OkAsync<SocialPostResponse>(Client.PostEmptyAsync($"{Posts}/{draft.Id}/publish", s.SuperAdmin.AccessToken));
        await _social.PublishDueAsync();

        _api.Meta.Containers.Where(c => c.CarouselItem).ShouldAllBe(c => !c.AiGenerated);
        _api.Meta.Containers.Single(c => c.Children is not null).AiGenerated.ShouldBeTrue();

        // a post with nothing made by AI goes out without the label
        _api.Meta.Reset();
        var other = await CreateAsync(s.Staff, Body("One view", [plain.Id], s.Instagram));
        other.AiLabel.On.ShouldBeFalse();
        await OkAsync<SocialPostResponse>(Client.PostEmptyAsync($"{Posts}/{other.Id}/publish", s.SuperAdmin.AccessToken));
        await _social.PublishDueAsync();
        _api.Meta.Containers.ShouldHaveSingleItem().AiGenerated.ShouldBeFalse();
    }

    [Fact]
    public async Task Taking_the_label_off_warns_and_a_writer_s_change_waits_for_approval_again()
    {
        var s = await ReadyAsync();
        var made = await RelitAsync(s.Staff, await _social.PictureAsync(s.Staff, "kitchen.jpg"));
        var draft = await CreateAsync(s.Staff, Body("The kitchen at dusk", [made.Id], s.Instagram));
        var time = DateTime.UtcNow.AddHours(3);
        var scheduled = await OkAsync<SocialPostResponse>(Client.PostJsonAsync($"{Posts}/{draft.Id}/schedule", new { scheduledAt = time }, s.SuperAdmin.AccessToken));
        scheduled.Status.ShouldBe(SocialPostStatus.Scheduled);

        var off = await OkAsync<SocialPostResponse>(Client.PutJsonAsync($"{Posts}/{draft.Id}/ai-label", new { on = false }, s.Staff.AccessToken));

        (off.AiLabel.On, off.AiLabel.Automatic, off.AiLabel.SetBy!.Id).ShouldBe((false, false, s.Staff.User.Id));
        off.Warnings.ShouldContain(SocialPostRules.AiLabelOffWarning);
        off.Status.ShouldBe(SocialPostStatus.AwaitingApproval);

        var automatic = await OkAsync<SocialPostResponse>(Client.PutJsonAsync($"{Posts}/{draft.Id}/ai-label", new { on = (bool?)null }, s.SuperAdmin.AccessToken));
        (automatic.AiLabel.On, automatic.AiLabel.Automatic, automatic.AiLabel.SetBy).ShouldBe((true, true, null));
        automatic.Warnings.ShouldNotContain(SocialPostRules.AiLabelOffWarning);

        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(s.SuperAdmin, RoleCodes.Admin, DomainCodes.Design);
        await (await Client.PutJsonAsync($"{Posts}/{draft.Id}/ai-label", new { on = false }, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
    }

    private sealed record Setup(AuthResponse SuperAdmin, AuthResponse Staff, long Instagram);

    private async Task<Setup> ReadyAsync()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var connection = await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        return new Setup(
            superAdmin, staff,
            connection.Accounts.Single(a => a is { Platform: SocialPlatform.Instagram, Status: SocialAccountStatus.Ok }).Id);
    }

    private static object Body(string caption, IEnumerable<long> pictures, long instagram)
        => new
        {
            caption,
            media = pictures.Select(id => new { assetId = id, altText = (string?)null }).ToArray(),
            targets = new[] { new { accountId = instagram, placement = "feed" } },
        };

    private Task<SocialPostResponse> CreateAsync(AuthResponse who, object body)
        => OkAsync<SocialPostResponse>(Client.PostJsonAsync(Posts, body, who.AccessToken), 201);
}

/// <summary>Higgsfield isn't set up on this server: nothing can be made, and the library says so.</summary>
public class SocialGenerationsOffTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Nothing_is_made_while_Higgsfield_isnt_set_up()
    {
        var steps = new AuthTestSteps(api);
        var social = new SocialTestSteps(api, steps);
        var (_, staff) = await social.PeopleAsync();
        var pool = await social.PictureAsync(staff, "pool.jpg");

        var listed = await (await steps.Client.GetAsync("/api/social/generations", staff.AccessToken)).ReadAsync<SocialGenerationsResponse>();
        (listed.Available, listed.CanMake).ShouldBe((false, true));
        await (await steps.Client.GetAsync("/api/social/generations/estimate?kind=relight", staff.AccessToken))
            .ShouldFailWithAsync(503, ErrorCodes.SocialGenerationUnavailable);
        await (await steps.Client.PostJsonAsync(
                "/api/social/generations", new { kind = "relight", sourceAssetId = pool.Id, preset = "dusk" }, staff.AccessToken))
            .ShouldFailWithAsync(503, ErrorCodes.SocialGenerationUnavailable);
    }
}
