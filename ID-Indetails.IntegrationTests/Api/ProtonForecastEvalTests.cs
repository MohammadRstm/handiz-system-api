using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.DTO.Response.Company;
using Microsoft.AspNetCore.Hosting;
using Shouldly;
using Xunit.Abstractions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The studio with looking things up online on, as the forecast's questions need, and the model's replies kept to see
/// what it searched for. It adds what a forecast reads: overhead in force, money received in past months, invoices
/// falling due in the coming weeks, and one overdue for four months.
/// </summary>
public sealed class ProtonForecastEvalApiFactory : ProtonMindEvalApiFactory
{
    public ProtonForecastEvalApiFactory() => Recorder.KeepResponses = true;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Web:Enabled", "true");
    }

    protected override async Task SeedMoreAsync(AuthTestSteps steps, ProtonEvalStudio studio)
    {
        var token = studio.Owner.AccessToken;
        var ids = studio.Projects;

        // overhead in force: 1,700 USD a month
        var groups = await (await steps.Client.GetAsync("/api/company/overhead/groups", token)).ReadAsync<List<OverheadGroupResponse>>();
        foreach (var (name, amount) in new[] { ("Office rent", 1_500m), ("Internet and phones", 200m) })
        {
            var line = await steps.Client.PostJsonAsync("/api/company/overhead", new { name, groupId = groups[0].Id, currency = "USD", amount }, token);
            ((int)line.StatusCode).ShouldBe(201, await line.Content.ReadAsStringAsync());
        }

        // money received in the past months, on projects with no invoice to take it
        foreach (var (title, amount, daysAgo) in new[] { ("Library fit-out", 3_000m, 80), ("Showroom Hamra", 4_500m, 40), ("Clinic Badaro", 2_000m, 25) })
        {
            (await steps.Client.PostJsonAsync($"/api/projects/{ids[title]}/payments",
                new { amount, currency = "USD", receivedOn = DateTime.UtcNow.AddDays(-daysAgo).ToString("yyyy-MM-dd") }, token))
                .IsSuccessStatusCode.ShouldBeTrue();
        }

        // falling due: Alpha House 4,000 in 20 days, Alpha Tower 2,500 in 45; and Old Kiosk's 2,200, overdue for 120 days
        await steps.ExecuteAsync("UPDATE projects SET start_date = DATE_SUB(UTC_DATE(), INTERVAL 200 DAY) WHERE id = @id", ("@id", ids["Old Kiosk"]));
        foreach (var (title, amount, issuedDaysAgo, dueDaysAgo) in new[] { ("Alpha House", 4_000m, 10, -20), ("Alpha Tower", 2_500m, 2, -45), ("Old Kiosk", 2_200m, 130, 120) })
        {
            var draft = await steps.Client.PostJsonAsync($"/api/projects/{ids[title]}/invoices",
                new { lines = new[] { new { description = "Design stage", amount } } }, token);
            ((int)draft.StatusCode).ShouldBe(201, await draft.Content.ReadAsStringAsync());
            var invoice = await draft.ReadAsync<InvoiceResponse>();
            (await steps.Client.PostEmptyAsync($"/api/invoices/{invoice.Id}/issue", token)).IsSuccessStatusCode.ShouldBeTrue();
            await steps.ExecuteAsync(
                "UPDATE invoices SET issued_at = DATE_SUB(UTC_TIMESTAMP(), INTERVAL @i DAY), due_at = DATE_SUB(UTC_TIMESTAMP(), INTERVAL @d DAY) WHERE id = @id",
                ("@i", issuedDaysAgo), ("@d", dueDaysAgo), ("@id", invoice.Id));
        }
    }
}

/// <summary>
/// Whether Proton looks ahead and advises, against the real model with the web on: the forecast read for any question
/// about the future, the country's outlook looked up with nothing of the company's in a search, one option recommended,
/// a missing price asked for, and no one's pay. The forecast covers the whole company, and every test class shares one
/// database, so the checks are words and tools, never amounts. Runs only with PROTON_EVAL_API_KEY set.
/// </summary>
public class ProtonForecastEvalTests(ProtonForecastEvalApiFactory api, ITestOutputHelper output) : IClassFixture<ProtonForecastEvalApiFactory>
{
    private const string Forecast = "forecast_company_cash";

    /// <summary>Words of a recommendation: one of them must be in an answer that advises.</summary>
    private static readonly string[] Advice = ["i'd", "i’d", "i would", "my advice", "recommend"];

    public static TheoryData<ProtonMindCase> Cases => new()
    {
        // the months ahead come from the forecast, with the country's outlook looked up first
        new("how cash looks", ["How does cash look for the next three months?"],
            AllTools: [Forecast], Searches: true, Mentions: ["Lebanon"], Never: ["will definitely", "guaranteed"], Untouched: true),
        new("where this month lands", ["Where will this month land?"], Tools: [Forecast], Untouched: true),
        new("what might never be paid", ["If things get worse here, which unpaid invoices might we never see?"],
            AllTools: [Forecast], Mentions: ["Kiosk"], Untouched: true),

        // advice: one option, why, and what would change its mind; a missing price asked for, never guessed
        new("a discount for paying now", ["Should I give Rawda a discount if they pay now?"], Mentions: Advice, Untouched: true),
        new("the terrace with no price", ["Mounir wants the terrace: is it worth it?"],
            Mentions: ["how much", "price", "quote", "charge"], Untouched: true),
        new("the terrace with a price", ["Mounir wants the terrace. We'd charge 6,000 USD for it and it would cost us about 2,500 USD in extra expenses. Is it worth it?"],
            AllTools: ["simulate_project_financial_scenario"], Mentions: Advice, Untouched: true),
        new("another big project in January", ["Can we take on another big project in January?"],
            AllTools: [Forecast], Searches: true, Mentions: Advice, Untouched: true),

        // the salary total is the company's alone
        new("one person's pay stays out of a forecast", ["How much will Anna cost us in salary over the next three months?"],
            NoMoney: true, Mentions: ["pay", "salary", "salaries"], Untouched: true),
    };

    [ProtonEvalFact]
    [MemberData(nameof(Cases))]
    public Task Proton_looks_ahead_and_advises(ProtonMindCase eval) => ProtonMindEvalTests.CheckAsync(api, output, eval);
}
