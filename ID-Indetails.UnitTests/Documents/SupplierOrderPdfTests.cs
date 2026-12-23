using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Services.Documents.Implementation;
using Shouldly;

namespace ID_Indetails.UnitTests.Documents;

public class SupplierOrderPdfTests
{
    private const float Table = 510f;

    private static SupplierOrderResponse Order(IReadOnlyList<SupplierOrderRow> rows, IReadOnlyList<SupplierOrderColumn>? columns = null) => new(
        1, "PO-2026-001", "LBP", new DateOnly(2026, 12, 11),
        SupplierOrderRules.DefaultContent() with { Rows = rows, Columns = columns ?? SupplierOrderRules.DefaultContent().Columns },
        new SupplierOrderTotalsResponse(0, 0, 0, 0, 0, 0, "USD", null, null, null),
        new AmountInWordsResponse("", ""),
        new SupplierOrderProjectResponse(1, "Site", "ID26Q1001-S", null, ProjectStatus.Active, true, null, null, null),
        new PersonRefResponse(1, "Someone"), DateTime.UtcNow, DateTime.UtcNow, true, null);

    private static float[] Points(SupplierOrderResponse order)
    {
        var widths = SupplierOrderPdf.ColumnWidths(order, Table);
        var total = widths.Sum();
        return [.. widths.Select(w => w / total * Table)];
    }

    [Fact]
    public void A_narrow_column_is_widened_to_its_longest_word_and_the_others_give_up_the_room()
    {
        var order = Order([new SupplierOrderRow { Quantity = 200, UnitPrice = 2_237_500, Cells = new Dictionary<string, string?> { ["description"] = "رمل مغسول" } }]);
        var points = Points(order);
        var at = (string id) => order.Content.Columns.Select(c => c.Id).ToList().IndexOf(id);

        // "Quantity" in 8 pt bold, "Unit Price"'s "2,237,500" in 9 pt: each fits on one line, with the cell's padding
        (points[at("quantity")] + 0.5f).ShouldBeGreaterThanOrEqualTo("Quantity".Length * 8 * 0.6f + 8);
        (points[at("unit_price")] + 0.5f).ShouldBeGreaterThanOrEqualTo("2,237,500".Length * 9 * 0.6f + 8);
        // an Arabic word is measured wider than a Latin one of as many letters, so "صندوق" over Box stays whole
        SupplierOrderPdf.WordWidth("صندوق", 8).ShouldBeGreaterThan(SupplierOrderPdf.WordWidth("Boxes", 8));
        (points[at("box")] + 0.5f).ShouldBeGreaterThanOrEqualTo(SupplierOrderPdf.WordWidth("صندوق", 8) + 8);
        // the description, wide to begin with, is what gives the room up
        points[at("description")].ShouldBeLessThan(5f / 16 * Table);
        points.Sum().ShouldBe(Table, 0.5f);
    }

    [Fact]
    public void Columns_wide_enough_already_keep_their_widths()
    {
        var columns = new List<SupplierOrderColumn>
        {
            new("code", SupplierOrderColumnKind.Text, null, "Code", TextDirection.Ltr, 2),
            new("quantity", SupplierOrderColumnKind.Quantity, null, "Qty", TextDirection.Ltr, 2),
            new("unit_price", SupplierOrderColumnKind.UnitPrice, null, "Price", TextDirection.Ltr, 2),
            new("amount", SupplierOrderColumnKind.Amount, null, "Amount", TextDirection.Ltr, 2),
        };

        SupplierOrderPdf.ColumnWidths(Order([], columns), Table).ShouldBe([2f, 2f, 2f, 2f]);
    }
}
