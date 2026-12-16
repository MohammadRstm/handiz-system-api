using System.Net;
using ID_Indetails.api.Business.Demo;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Demo;
using ID_Indetails.api.DTO.Response.DevSignIn;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The demo server's access code (docs/demo.md, "Access code"): nothing answers before it but what the access page and the
/// lead's website need. The code is Demo:AccessCode alone.
/// </summary>
public class DemoAccessTests(DemoApiFactory api) : IClassFixture<DemoApiFactory>
{
    [Fact]
    public async Task Without_the_code_only_the_access_page_and_the_website_answer()
    {
        var client = api.CreateClientWithoutAccess();

        await (await client.GetAsync("/api/auth/me")).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
        await (await client.GetAsync("/api/dev/accounts")).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
        await (await client.PostJsonAsync("/api/auth/login", new { email = "a@b.test", password = "x" })).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
        await (await client.PostEmptyAsync("/api/demo/reset")).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
        await (await client.GetAsync("/api/demo/presentation")).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
        await (await client.GetAsync("/api/demo/access/check")).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);

        (await client.GetAsync("/api/health")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/api/company/branding")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/api/public/website/settings")).StatusCode.ShouldNotBe(HttpStatusCode.Unauthorized);
        var status = await (await client.GetAsync("/api/demo")).ReadAsync<DemoStatusResponse>();
        status.Enabled.ShouldBeTrue();
        status.Access.ShouldBeFalse();
    }

    [Fact]
    public async Task A_signed_download_link_passes_without_the_code_and_an_upload_does_not()
    {
        // Higgsfield downloads the pictures it is sent through the local store's signed links, and has no code: the
        // link reaches the store, which answers for its token (a made-up one isn't found), while uploads stay closed
        var client = api.CreateClientWithoutAccess();

        (await client.GetAsync("/api/content-store/objects/not-a-signed-link")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var part = new HttpRequestMessage(HttpMethod.Put, "/api/content-store/parts/not-a-signed-link") { Content = new ByteArrayContent([1, 2, 3]) };
        await (await client.SendAsync(part)).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
    }

    [Fact]
    public async Task The_right_code_gives_the_browser_a_cookie_that_opens_everything()
    {
        var client = api.CreateClientWithoutAccess();
        await (await client.PostJsonAsync("/api/demo/access", new { code = "not-the-code-at-all" })).ShouldFailWithAsync(401, ErrorCodes.DemoAccessCodeWrong);
        await (await client.PostJsonAsync("/api/demo/access", new { code = "" })).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);

        // case, spaces and dashes don't matter
        var entered = await client.PostJsonAsync("/api/demo/access", new { code = " TEST-DEMO-ACCESS-CODE " });
        entered.IsSuccessStatusCode.ShouldBeTrue(await entered.Content.ReadAsStringAsync());
        var setCookie = entered.SetCookieHeaders().Single(h => h.StartsWith(DemoAccessRules.CookieName + "=", StringComparison.Ordinal));
        setCookie.ShouldContain("httponly", Case.Insensitive);
        setCookie.ShouldContain("secure", Case.Insensitive);
        setCookie.ShouldContain("samesite=strict", Case.Insensitive);
        setCookie.ShouldContain("path=/;", Case.Insensitive);

        var cookie = setCookie.Split(';')[0];
        (await SendAsync(client, HttpMethod.Get, "/api/demo/access/check", cookie)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var status = await (await SendAsync(client, HttpMethod.Get, "/api/demo", cookie)).ReadAsync<DemoStatusResponse>();
        status.Access.ShouldBeTrue();

        // a made-up or changed cookie opens nothing
        await (await SendAsync(client, HttpMethod.Get, "/api/demo/access/check", cookie + "0")).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
        var expired = $"{DemoAccessRules.CookieName}={DemoAccessRules.Token(DateTimeOffset.UtcNow.AddMinutes(-1), DemoAccessRules.Hash(DemoApiFactory.AccessCode), ApiFactory.SigningKey)}";
        await (await SendAsync(client, HttpMethod.Get, "/api/demo/access/check", expired)).ShouldFailWithAsync(401, ErrorCodes.DemoAccessRequired);
    }

    [Fact]
    public async Task Sign_in_as_is_part_of_the_demo_behind_the_code()
    {
        var steps = new AuthTestSteps(api);
        await steps.ActiveSuperAdminAsync();
        var accounts = await (await api.CreateApiClient().GetAsync("/api/dev/accounts")).ReadAsync<DevAccountsResponse>();
        accounts.Groups.ShouldContain(g => g.Label == "Super admins");
    }

    [Fact]
    public async Task Reset_leaves_a_request_for_the_reset_container_and_shows_how_it_goes()
    {
        var client = api.CreateApiClient();
        var request = Path.Combine(api.StateRoot, DemoResetRules.RequestFile);
        var status = Path.Combine(api.StateRoot, DemoResetRules.StatusFile);
        // the state folder exists once the API has written to it: on a fresh run, not yet
        Directory.CreateDirectory(api.StateRoot);
        File.Delete(request);
        File.Delete(status);

        (await (await client.GetAsync("/api/demo/reset")).ReadAsync<DemoResetResponse>()).State.ShouldBe(DemoResetRules.Idle);
        (await (await client.PostEmptyAsync("/api/demo/reset")).ReadAsync<DemoResetResponse>()).State.ShouldBe(DemoResetRules.Queued);
        File.Exists(request).ShouldBeTrue();
        // asked again while it waits: nothing more
        (await (await client.PostEmptyAsync("/api/demo/reset")).ReadAsync<DemoResetResponse>()).State.ShouldBe(DemoResetRules.Queued);

        // the container takes the request and writes how it goes
        File.Delete(request);
        await File.WriteAllTextAsync(status, """{"state":"running","at":"2026-12-11T01:00:02Z"}""");
        (await (await client.GetAsync("/api/demo/reset")).ReadAsync<DemoResetResponse>()).State.ShouldBe(DemoResetRules.Running);
        await File.WriteAllTextAsync(status, """{"state":"done","at":"2026-12-11T01:00:40Z"}""");
        var done = await (await client.GetAsync("/api/demo/reset")).ReadAsync<DemoResetResponse>();
        done.State.ShouldBe(DemoResetRules.Done);
        done.At.ShouldBe(new DateTime(2026, 12, 11, 1, 0, 40, DateTimeKind.Utc));
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string cookie)
    {
        var message = new HttpRequestMessage(method, url);
        message.Headers.Add("Cookie", cookie);
        return client.SendAsync(message);
    }
}
