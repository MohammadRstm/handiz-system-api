using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

public class SupplierOrderTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    private async Task<SupplierOrderResponse> CreateAsync(long projectId, string token, object? body = null)
    {
        var response = await Client.PostJsonAsync($"/api/projects/{projectId}/supplier-orders", body ?? new { }, token);
        ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<SupplierOrderResponse>();
    }

    private async Task<SupplierOrderResponse> SaveAsync(SupplierOrderResponse order, SupplierOrderContent content, string token, string? currency = null)
    {
        var response = await Client.PutJsonAsync($"/api/supplier-orders/{order.Id}",
            new { currency = currency ?? order.Currency, orderDate = order.OrderDate, content, updatedAt = order.UpdatedAt }, token);
        ((int)response.StatusCode).ShouldBe(200, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<SupplierOrderResponse>();
    }

    private async Task<PagedResponse<SupplierOrderSummaryResponse>> ListAsync(string query, string token)
    {
        var response = await Client.GetAsync($"/api/supplier-orders{query}", token);
        ((int)response.StatusCode).ShouldBe(200, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<PagedResponse<SupplierOrderSummaryResponse>>();
    }

    /// <summary>The example order: three profiles, two priced by quantity and unit price, one by amount alone.</summary>
    private static SupplierOrderContent WithRows(SupplierOrderContent content) => content with
    {
        Rows =
        [
            new SupplierOrderRow { Quantity = 120, UnitPrice = 2.1m, Cells = new Dictionary<string, string?> { ["code"] = "ALP-TH-TG2814-3M", ["description"] = "PROFILE ALUMINIUM 6114 للجفصين" } },
            new SupplierOrderRow { Quantity = 182, UnitPrice = 1.25m, Discount = 10, Cells = new Dictionary<string, string?> { ["code"] = "ONE-508", ["box"] = "0" } },
            new SupplierOrderRow { Amount = 399.5m, Cells = new Dictionary<string, string?> { ["description"] = "  RECESSED TRACK 2MT  ", ["part"] = " " } },
        ],
        Tax = 10,
        Discount = 5,
    };

    [Fact]
    public async Task An_execution_employee_drafts_an_order_with_the_usual_columns_and_the_server_works_out_the_amounts()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        // not on the site's staff: any Execution employee writes orders
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        var order = await CreateAsync(site.Id, rami.AccessToken);
        order.Number.ShouldStartWith($"PO-{order.CreatedAt.Year}-");
        order.Currency.ShouldBe("USD");
        order.CreatedBy.Id.ShouldBe(rami.User.Id);
        order.Project.Id.ShouldBe(site.Id);
        order.Project.IsOpen.ShouldBeTrue();
        order.CanEdit.ShouldBeTrue();
        order.Content.Rows.ShouldBeEmpty();
        order.Content.Columns.Select(c => c.Kind).ShouldBe(
        [
            SupplierOrderColumnKind.Text, SupplierOrderColumnKind.Text, SupplierOrderColumnKind.Number, SupplierOrderColumnKind.Number,
            SupplierOrderColumnKind.Number, SupplierOrderColumnKind.Quantity, SupplierOrderColumnKind.UnitPrice,
            SupplierOrderColumnKind.Discount, SupplierOrderColumnKind.Amount,
        ]);
        order.Content.Columns.Single(c => c.Kind == SupplierOrderColumnKind.Quantity).LabelAr.ShouldBe("الكمية");

        var saved = await SaveAsync(order, WithRows(order.Content), rami.AccessToken);
        saved.Content.Rows.Select(r => r.Amount).ShouldBe([252m, 204.75m, 399.5m]);
        saved.Content.Rows[2].Cells.ShouldBe(new Dictionary<string, string?> { ["description"] = "RECESSED TRACK 2MT" });
        saved.Totals.ShouldSatisfyAllConditions(
            t => t.Rows.ShouldBe(3),
            t => t.ItemCount.ShouldBe(302m),
            t => t.Sum.ShouldBe(856.25m),
            t => t.Total.ShouldBe(861.25m),
            t => t.OtherCurrency.ShouldBe("LBP"));
        saved.AmountInWords.English.ShouldBe("Eight hundred sixty-one US dollars and twenty-five cents only");
        saved.AmountInWords.Arabic.ShouldBe("فقط ثمانمائة وواحد وستون دولار أمريكي وخمسة وعشرون سنت لا غير");

        // the project's money is untouched: an order is a paper only
        (await _steps.ScalarAsync<int>($"SELECT COUNT(*) FROM activity_events WHERE project_id = {site.Id} AND kind LIKE '%order%'")).ShouldBe(0);
    }

    [Fact]
    public async Task People_see_only_their_own_orders_and_admins_see_everyones()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, layla) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, executionAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        var ramis = await CreateAsync(site.Id, rami.AccessToken);
        var laylas = await CreateAsync(site.Id, layla.AccessToken);

        (await ListAsync($"?projectId={site.Id}", rami.AccessToken)).Items.Select(o => o.Id).ShouldBe([ramis.Id]);
        (await ListAsync($"?projectId={site.Id}", executionAdmin.AccessToken)).Items.Select(o => o.Id).ShouldBe([laylas.Id, ramis.Id]);

        // someone else's order reads as not found, for reading, saving, copying, printing and deleting
        await (await Client.GetAsync($"/api/supplier-orders/{laylas.Id}", rami.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        await (await Client.PostEmptyAsync($"/api/supplier-orders/{laylas.Id}/duplicate", rami.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        await (await Client.GetAsync($"/api/supplier-orders/{laylas.Id}/pdf", rami.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        await (await Client.DeleteAsync($"/api/supplier-orders/{laylas.Id}", rami.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);

        // an admin edits anyone's
        var edited = await SaveAsync(laylas, WithRows(laylas.Content), executionAdmin.AccessToken);
        edited.Totals.Total.ShouldBe(861.25m);

        // Design has no supplier orders
        await (await Client.GetAsync("/api/supplier-orders", designer.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostJsonAsync($"/api/projects/{site.Id}/supplier-orders", new { }, designer.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Orders_are_found_by_number_or_project_newest_first_with_the_last_edited_flagged_and_name_no_supplier()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var tyre = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var sidon = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        var first = await CreateAsync(tyre.Id, rami.AccessToken);
        var second = await CreateAsync(tyre.Id, rami.AccessToken);
        // a new order takes no supplier; one is named, optionally, when the order is saved
        var third = await CreateAsync(sidon.Id, rami.AccessToken, new { supplierName = "Khoury Tiles" });
        third.SupplierName.ShouldBeNull();
        (await ListAsync("?search=khoury", rami.AccessToken)).Items.ShouldBeEmpty();
        var named = await (await Client.PutJsonAsync($"/api/supplier-orders/{third.Id}",
            new { currency = "USD", orderDate = third.OrderDate, content = third.Content, updatedAt = third.UpdatedAt, supplierName = "  Khoury Tiles  " }, rami.AccessToken))
            .ReadAsync<SupplierOrderResponse>();
        named.SupplierName.ShouldBe("Khoury Tiles");
        (await ListAsync("?search=khoury", rami.AccessToken)).Items.Select(o => o.Id).ShouldBe([third.Id]);
        third = named;

        (await ListAsync($"?search={Uri.EscapeDataString(tyre.Title)}", rami.AccessToken)).Items.Select(o => o.Id).ShouldBe([second.Id, first.Id]);
        (await ListAsync($"?search={first.Number}", rami.AccessToken)).Items.Select(o => o.Id).ShouldBe([first.Id]);
        (await ListAsync($"?search={Uri.EscapeDataString(sidon.Title)}", rami.AccessToken)).Items.Select(o => o.Id).ShouldBe([third.Id]);

        // nothing is flagged until an order is changed; then the most recently changed of the project's orders is
        (await ListAsync($"?projectId={tyre.Id}", rami.AccessToken)).Items.ShouldAllBe(o => !o.LastEdited);
        await SaveAsync(first, first.Content, rami.AccessToken);
        var listed = (await ListAsync($"?projectId={tyre.Id}", rami.AccessToken)).Items;
        listed.Select(o => (o.Id, o.LastEdited)).ShouldBe([(second.Id, false), (first.Id, true)]);

        // a project's only order is never flagged: there is nothing to tell it apart from
        await SaveAsync(third, third.Content, rami.AccessToken);
        (await ListAsync($"?projectId={sidon.Id}", rami.AccessToken)).Items.Single().LastEdited.ShouldBeFalse();
        // each order carries its project's look, for its tile
        listed[0].Project.Tint.ShouldBe(tyre.Tint);
    }

    [Fact]
    public async Task Quantity_unit_price_and_amount_columns_stay_and_a_row_needs_an_amount_or_both()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var order = await CreateAsync(site.Id, rami.AccessToken);
        var url = $"/api/supplier-orders/{order.Id}";

        var noAmount = order.Content with { Columns = order.Content.Columns.Where(c => c.Kind != SupplierOrderColumnKind.Amount).ToList() };
        var refused = await (await Client.PutJsonAsync(url, new { currency = "USD", orderDate = order.OrderDate, content = noAmount }, rami.AccessToken))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        refused.Errors!["content.columns"].ShouldContain("An order has one amount column.");

        var unpriced = order.Content with { Rows = [new SupplierOrderRow { Quantity = 4 }] };
        var missing = await (await Client.PutJsonAsync(url, new { currency = "USD", orderDate = order.OrderDate, content = unpriced }, rami.AccessToken))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        missing.Errors!["content.rows[0].amount"].ShouldContain("Enter the amount, or the quantity and the unit price.");

        // free columns can be renamed, reordered, added and taken out
        var reshaped = order.Content with
        {
            Columns =
            [
                new("amount", SupplierOrderColumnKind.Amount, "المبلغ", null, TextDirection.Ltr, 2),
                new("item", SupplierOrderColumnKind.Text, null, "Item", TextDirection.Rtl, 4),
                new("quantity", SupplierOrderColumnKind.Quantity, "الكمية", "Qty"),
                new("unit_price", SupplierOrderColumnKind.UnitPrice, null, "Price"),
            ],
            Fields = [],
            Rows = [new SupplierOrderRow { Quantity = 2, UnitPrice = 3.5m, Cells = new Dictionary<string, string?> { ["item"] = "براغي" } }],
        };
        var saved = await SaveAsync(order, reshaped, rami.AccessToken);
        saved.Content.Columns.Select(c => c.Id).ShouldBe(["amount", "item", "quantity", "unit_price"]);
        saved.Content.Rows.Single().Amount.ShouldBe(7m);

        // a value in a column the order doesn't have is refused
        var stray = reshaped with { Rows = [new SupplierOrderRow { Amount = 1, Cells = new Dictionary<string, string?> { ["code"] = "X" } }] };
        await (await Client.PutJsonAsync(url, new { currency = "USD", orderDate = order.OrderDate, content = stray }, rami.AccessToken))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task An_order_in_pounds_shows_its_dollars_at_the_companys_rate_on_its_date()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        // a day of its own in the past, so other tests' rates don't come into it
        var day = new DateOnly(2003, 1, 1).AddDays(Random.Shared.Next(0, 3000));
        // straight into the table: a rate added through the API must come after the latest one
        await _steps.ExecuteAsync(
            $"INSERT INTO exchange_rates (currency, rate_per_usd, effective_from, created_at) VALUES ('LBP', 89500, '{day:yyyy-MM-dd}', UTC_TIMESTAMP())");

        var order = await CreateAsync(site.Id, rami.AccessToken, new { currency = "LBP", orderDate = day.ToString("yyyy-MM-dd") });
        var saved = await SaveAsync(order, order.Content with { Rows = [new SupplierOrderRow { Quantity = 10, UnitPrice = 8_950_000.4m }] }, rami.AccessToken);
        saved.Content.Rows.Single().Amount.ShouldBe(89_500_004m);
        saved.Totals.ShouldSatisfyAllConditions(
            t => t.Total.ShouldBe(89_500_004m),
            t => t.OtherCurrency.ShouldBe("USD"),
            t => t.LbpPerUsd.ShouldBe(89_500m),
            t => t.RateFrom.ShouldBe(day),
            t => t.OtherTotal.ShouldBe(1000m));
        saved.AmountInWords.English.ShouldBe("Eighty-nine million five hundred thousand four Lebanese pounds only");

        var rate = await (await Client.GetAsync($"/api/supplier-orders/rate?date={day:yyyy-MM-dd}", rami.AccessToken)).ReadAsync<SupplierOrderRateResponse>();
        rate.LbpPerUsd.ShouldBe(89_500m);
    }

    [Fact]
    public async Task An_order_saved_by_someone_else_since_is_not_overwritten()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, executionAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var order = await CreateAsync(site.Id, rami.AccessToken);

        await SaveAsync(order, WithRows(order.Content), executionAdmin.AccessToken);
        await (await Client.PutJsonAsync($"/api/supplier-orders/{order.Id}",
                new { currency = "USD", orderDate = order.OrderDate, content = order.Content, updatedAt = order.UpdatedAt }, rami.AccessToken))
            .ShouldFailWithAsync(409, ErrorCodes.SupplierOrderChanged);
    }

    [Fact]
    public async Task A_duplicate_is_a_new_numbered_order_and_a_deleted_one_is_gone()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var created = await CreateAsync(site.Id, rami.AccessToken);
        var order = await SaveAsync(created, WithRows(created.Content), rami.AccessToken);

        var response = await Client.PostEmptyAsync($"/api/supplier-orders/{order.Id}/duplicate", rami.AccessToken);
        ((int)response.StatusCode).ShouldBe(201);
        var copy = await response.ReadAsync<SupplierOrderResponse>();
        copy.Number.ShouldNotBe(order.Number);
        copy.Totals.Total.ShouldBe(order.Totals.Total);
        copy.Content.Rows.Count.ShouldBe(3);

        ((int)(await Client.DeleteAsync($"/api/supplier-orders/{order.Id}", rami.AccessToken)).StatusCode).ShouldBe(204);
        await (await Client.GetAsync($"/api/supplier-orders/{order.Id}", rami.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        (await ListAsync($"?projectId={site.Id}", rami.AccessToken)).Items.ShouldNotContain(o => o.Id == order.Id);
    }

    [Fact]
    public async Task A_completed_projects_orders_are_closed_but_can_still_be_read_and_printed()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var created = await CreateAsync(site.Id, rami.AccessToken);
        var order = await SaveAsync(created, WithRows(created.Content), rami.AccessToken);
        (await Client.PostEmptyAsync($"/api/projects/{site.Id}/complete", superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();

        await (await Client.PostJsonAsync($"/api/projects/{site.Id}/supplier-orders", new { }, rami.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.ProjectLocked);
        await (await Client.PutJsonAsync($"/api/supplier-orders/{order.Id}", new { currency = "USD", orderDate = order.OrderDate, content = order.Content }, rami.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.ProjectLocked);
        await (await Client.DeleteAsync($"/api/supplier-orders/{order.Id}", rami.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.ProjectLocked);

        var read = await (await Client.GetAsync($"/api/supplier-orders/{order.Id}", rami.AccessToken)).ReadAsync<SupplierOrderResponse>();
        read.CanEdit.ShouldBeFalse();
        read.Project.IsOpen.ShouldBeFalse();

        var pdf = await Client.GetAsync($"/api/supplier-orders/{order.Id}/pdf", rami.AccessToken);
        ((int)pdf.StatusCode).ShouldBe(200, await pdf.Content.ReadAsStringAsync());
        pdf.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        pdf.Content.Headers.ContentDisposition!.FileName!.Trim('"').ShouldBe($"{order.Number.ToLowerInvariant()}.pdf");
        (await pdf.Content.ReadAsByteArrayAsync()).Take(4).ShouldBe("%PDF"u8.ToArray());
    }

    [Fact]
    public async Task Design_projects_keep_no_orders()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var design = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await (await Client.PostJsonAsync($"/api/projects/{design.Id}/supplier-orders", new { }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.NotForThisDomain);

        var projects = await (await Client.GetAsync("/api/supplier-orders/projects", superAdmin.AccessToken)).ReadAsync<List<SupplierOrderProjectResponse>>();
        projects.ShouldNotContain(p => p.Id == design.Id);
    }
}
