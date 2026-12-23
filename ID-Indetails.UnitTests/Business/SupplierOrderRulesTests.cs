using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Validators.Execution;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class SupplierOrderRulesTests
{
    [Fact]
    public void A_rows_amount_is_quantity_times_unit_price_less_its_discount_when_both_are_given()
    {
        SupplierOrderRules.RowAmount(new SupplierOrderRow { Quantity = 120, UnitPrice = 2.1m }, "USD").ShouldBe(252m);
        SupplierOrderRules.RowAmount(new SupplierOrderRow { Quantity = 3, UnitPrice = 0.335m, Discount = 0 }, "USD").ShouldBe(1.01m);
        SupplierOrderRules.RowAmount(new SupplierOrderRow { Quantity = 182, UnitPrice = 1.25m, Discount = 10 }, "USD").ShouldBe(204.75m);
        // the amount typed in stands when the quantity or the unit price is missing
        SupplierOrderRules.RowAmount(new SupplierOrderRow { Quantity = 4, Amount = 99m }, "USD").ShouldBe(99m);
        SupplierOrderRules.RowAmount(new SupplierOrderRow(), "USD").ShouldBeNull();
        // pounds are whole
        SupplierOrderRules.RowAmount(new SupplierOrderRow { Quantity = 3, UnitPrice = 1000.5m }, "LBP").ShouldBe(3002m);
    }

    [Fact]
    public void The_totals_add_the_quantities_and_amounts_then_the_tax_less_the_discount()
    {
        var content = new SupplierOrderContent
        {
            Rows = [new SupplierOrderRow { Quantity = 120, UnitPrice = 2.1m }, new SupplierOrderRow { Quantity = 182, UnitPrice = 1.25m }, new SupplierOrderRow { Quantity = 47, Amount = 399.5m }],
            Tax = 12,
            Discount = 2,
        };

        SupplierOrderRules.Compute(content, "USD").ShouldBe(new SupplierOrderRules.Totals(3, 349m, 879m, 12m, 2m, 889m));
    }

    [Fact]
    public void The_other_currency_is_worked_out_at_the_rate_and_is_missing_without_one()
    {
        SupplierOrderRules.Converted(879m, "USD", 89_500m).ShouldBe(78_670_500m);
        SupplierOrderRules.Converted(78_670_500m, "LBP", 89_500m).ShouldBe(879m);
        SupplierOrderRules.Converted(879m, "USD", null).ShouldBeNull();
        SupplierOrderRules.OtherCurrency("USD").ShouldBe("LBP");
        SupplierOrderRules.OtherCurrency("LBP").ShouldBe("USD");
    }

    [Fact]
    public void Numbers_run_by_year_and_people_reach_their_own_orders_unless_they_manage_all()
    {
        SupplierOrderRules.Number(2026, 7).ShouldBe("PO-2026-007");
        SupplierOrderRules.Number(2026, 1234).ShouldBe("PO-2026-1234");
        SupplierOrderRules.CanReach(isOwn: true, canManageAll: false).ShouldBeTrue();
        SupplierOrderRules.CanReach(isOwn: false, canManageAll: true).ShouldBeTrue();
        SupplierOrderRules.CanReach(isOwn: false, canManageAll: false).ShouldBeFalse();
    }

    [Fact]
    public void A_new_order_starts_with_the_papers_columns_and_passes_the_checks()
    {
        var content = SupplierOrderRules.DefaultContent();
        content.Columns.Select(c => c.LabelEn).ShouldBe(["Product Code", "Description", "Filling", "Box", "Part", "Quantity", "Unit Price", "Discount %", "Amount"]);
        content.Columns.ShouldAllBe(c => !string.IsNullOrWhiteSpace(c.LabelAr));
        SupplierOrderContentCheck.Failures(content).ShouldBeEmpty();
    }

    [Fact]
    public void The_check_names_each_problem_where_it_is()
    {
        var defaults = SupplierOrderRules.DefaultContent();
        var content = defaults with
        {
            Columns = [.. defaults.Columns.Where(c => c.Kind != SupplierOrderColumnKind.UnitPrice), defaults.Columns[0] with { LabelAr = " ", LabelEn = null }],
            Rows =
            [
                new SupplierOrderRow { Quantity = -1, Amount = 5 },
                new SupplierOrderRow { Discount = 120, Amount = 1, Cells = new Dictionary<string, string?> { ["filling"] = "two" } },
                new SupplierOrderRow { Quantity = 2 },
            ],
            Tax = -3,
        };

        var failures = SupplierOrderContentCheck.Failures(content).Select(f => (f.PropertyName, f.ErrorMessage)).ToList();
        failures.ShouldContain(("content.columns", "An order has one unit price column."));
        failures.ShouldContain(("content.columns[8].id", "Each column needs its own key."));
        failures.ShouldContain(("content.columns[8].labelEn", "Name the column in Arabic or English."));
        failures.ShouldContain(("content.rows[0].quantity", "The quantity can't be negative."));
        failures.ShouldContain(("content.rows[1].discount", "The discount is 0 to 100%."));
        failures.ShouldContain(("content.rows[1].cells.filling", "Enter a number."));
        failures.ShouldContain(("content.rows[2].amount", "Enter the amount, or the quantity and the unit price."));
        failures.ShouldContain(("content.tax", "The tax can't be negative."));
    }
}

public class SupplierOrderColumnWidthTests
{
    [Theory]
    [InlineData(0.5, true)]
    [InlineData(1.37, true)]
    [InlineData(12, true)]
    [InlineData(0.4, false)]
    [InlineData(12.5, false)]
    public void A_column_is_any_width_from_half_to_twelve(decimal width, bool fine)
    {
        var defaults = SupplierOrderRules.DefaultContent();
        var content = defaults with { Columns = [.. defaults.Columns.Select((c, i) => i == 0 ? c with { Width = width } : c)] };
        SupplierOrderContentCheck.Failures(content).Any(f => f.PropertyName == "content.columns[0].width").ShouldBe(!fine);
    }
}

public class AmountInWordsTests
{
    [Theory]
    [InlineData(879, "USD", "فقط ثمانمائة وتسعة وسبعون دولار أمريكي لا غير", "Eight hundred seventy-nine US dollars only")]
    [InlineData(0, "USD", "فقط صفر دولار أمريكي لا غير", "Zero US dollars only")]
    [InlineData(12.5, "USD", "فقط اثنا عشر دولار أمريكي وخمسون سنت لا غير", "Twelve US dollars and fifty cents only")]
    [InlineData(2000, "USD", "فقط ألفان دولار أمريكي لا غير", "Two thousand US dollars only")]
    [InlineData(78670500, "LBP", "فقط ثمانية وسبعون مليون وستمائة وسبعون ألف وخمسمائة ليرة لبنانية لا غير", "Seventy-eight million six hundred seventy thousand five hundred Lebanese pounds only")]
    [InlineData(3_000_015, "LBP", "فقط ثلاثة ملايين وخمسة عشر ليرة لبنانية لا غير", "Three million fifteen Lebanese pounds only")]
    public void An_amount_is_written_out_in_arabic_and_english(decimal amount, string currency, string arabic, string english)
        => AmountInWords.Write(amount, currency).ShouldBe((arabic, english));

    [Fact]
    public void Arabic_numbers_follow_their_scales()
    {
        AmountInWords.ArabicNumber(1000).ShouldBe("ألف");
        AmountInWords.ArabicNumber(5000).ShouldBe("خمسة آلاف");
        AmountInWords.ArabicNumber(11000).ShouldBe("أحد عشر ألف");
        AmountInWords.ArabicNumber(1_000_001).ShouldBe("مليون وواحد");
        AmountInWords.ArabicNumber(210).ShouldBe("مائتان وعشرة");
    }
}
