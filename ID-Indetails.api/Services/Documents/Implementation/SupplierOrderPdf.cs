using System.Globalization;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TextDirection = ID_Indetails.api.Enums.TextDirection;

namespace ID_Indetails.api.Services.Documents.Implementation;

/// <summary>
/// A supplier order as a PDF, in Arabic and English together: the company's letterhead, the supplier and the order's
/// details, the table with each column's two names, the totals, the amount in words, and "Page x of y". Made with
/// QuestPDF rather than MigraDoc, which can't join Arabic letters or run text right to left. Latin text is in Lato,
/// which QuestPDF carries, and Arabic in Noto Sans Arabic, built into the assembly, so it looks the same on any server.
/// </summary>
public static class SupplierOrderPdf
{
    private const string Latin = "Lato";
    private const string Arabic = "Noto Sans Arabic";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly Color Ink = Color.FromHex("#1F2625");
    private static readonly Color Muted = Color.FromHex("#6B7674");
    private static readonly Color Line = Color.FromHex("#DDE2E0");
    private static readonly Color Shade = Color.FromHex("#F3F5F4");

    static SupplierOrderPdf()
    {
        // the company is under the Community licence's revenue limit (owner, 22 Dec 2026)
        QuestPDF.Settings.License = LicenseType.Community;
        var assembly = typeof(SupplierOrderPdf).Assembly;
        FontManager.RegisterFontFromEmbeddedResource(assembly, "fonts.NotoSansArabic-Regular.ttf");
        FontManager.RegisterFontFromEmbeddedResource(assembly, "fonts.NotoSansArabic-Bold.ttf");
    }

    public static byte[] Render(SupplierOrderResponse order, Letterhead head, DateOnly printedOn)
        => Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(s => s.FontFamily(Latin, Arabic).FontSize(9).FontColor(Ink));
            page.Header().Element(c => Heading(c, head, order));
            page.Content().PaddingVertical(10).Column(column =>
            {
                column.Spacing(12);
                column.Item().Element(c => Parties(c, order));
                column.Item().Element(c => Table(c, order));
                column.Item().Element(c => Totals(c, order));
                column.Item().Element(c => Words(c, order));
                if (!string.IsNullOrWhiteSpace(order.Content.Note))
                {
                    column.Item().Text(t => t.Span(order.Content.Note).DirectionAuto().FontColor(Muted));
                }
            });
            page.Footer().BorderTop(0.75f).BorderColor(Line).PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Text($"{order.Number} · Printed {printedOn.ToString("MMM d, yyyy", Invariant)}").FontSize(7.5f).FontColor(Muted);
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Muted));
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();

    private static void Heading(IContainer container, Letterhead head, SupplierOrderResponse order)
        => container.BorderBottom(0.75f).BorderColor(Line).PaddingBottom(8).Row(row =>
        {
            if (head.Logo is not null)
            {
                row.ConstantItem(1.4f, Unit.Centimetre).Height(1.2f, Unit.Centimetre).Image(head.Logo).FitArea();
                row.ConstantItem(8);
            }

            row.RelativeItem().Column(company =>
            {
                company.Item().Text(head.CompanyName).FontSize(14).Bold();
                var contact = string.Join(" · ", new[] { head.Website, head.Address }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (contact.Length > 0)
                {
                    company.Item().Text(contact).FontSize(8.5f).FontColor(Muted);
                }
            });
            row.ConstantItem(6, Unit.Centimetre).AlignRight().Column(right =>
            {
                right.Item().AlignRight().Text(t =>
                {
                    t.Span("طلبية").DirectionFromRightToLeft().Bold().FontSize(11);
                    t.Span("  ·  SUPPLIER ORDER").FontSize(8).Bold().FontColor(Muted);
                });
                right.Item().AlignRight().Text(order.Number).FontSize(12).Bold();
            });
        });

    /// <summary>
    /// The supplier, when the order names one, and the header fields that are filled in, on one side; the order's
    /// number, date, currency and project on the other. With neither, that side isn't drawn at all.
    /// </summary>
    private static void Parties(IContainer container, SupplierOrderResponse order)
        => container.Row(row =>
        {
            var filled = order.Content.Fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();
            if (order.SupplierName is not null || filled.Count > 0)
            {
                row.RelativeItem(3).Element(Box).Column(fields =>
                {
                    fields.Spacing(3);
                    if (order.SupplierName is { } supplier)
                    {
                        fields.Item().Element(c => Labelled(c, "المورّد", "Supplier", supplier, TextDirection.Auto, strong: true));
                    }

                    foreach (var field in filled)
                    {
                        fields.Item().Element(c => Labelled(c, field.LabelAr, field.LabelEn, field.Value!, field.Direction));
                    }
                });
                row.ConstantItem(10);
            }

            row.RelativeItem(2).Element(Box).Column(details =>
            {
                details.Spacing(3);
                details.Item().Element(c => Labelled(c, "رقم الطلبية", "Order No.", order.Number, TextDirection.Ltr, strong: true));
                details.Item().Element(c => Labelled(c, "التاريخ", "Date", order.OrderDate.ToString("dd/MM/yyyy", Invariant), TextDirection.Ltr));
                details.Item().Element(c => Labelled(c, "العملة", "Currency", CurrencyName(order.Currency), TextDirection.Auto));
                details.Item().Element(c => Labelled(c, "المشروع", "Project", $"{order.Project.Title} · {order.Project.Code}", TextDirection.Auto));
            });
        });

    private static void Table(IContainer container, SupplierOrderResponse order)
    {
        var columns = order.Content.Columns;
        var widths = ColumnWidths(order, TableWidthPt);
        container.Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach (var width in widths)
                {
                    definition.RelativeColumn(width);
                }
            });
            table.Header(header =>
            {
                foreach (var column in columns)
                {
                    header.Cell().Background(Shade).Border(0.5f).BorderColor(Line).Padding(3).Column(names =>
                    {
                        if (!string.IsNullOrWhiteSpace(column.LabelAr))
                        {
                            names.Item().AlignCenter().Text(t => t.Span(column.LabelAr).DirectionFromRightToLeft().FontSize(8).Bold());
                        }

                        if (!string.IsNullOrWhiteSpace(column.LabelEn))
                        {
                            names.Item().AlignCenter().Text(t => t.Span(column.LabelEn).DirectionFromLeftToRight().FontSize(8).Bold());
                        }
                    });
                }
            });

            foreach (var row in order.Content.Rows)
            {
                foreach (var column in columns)
                {
                    var (value, numeric) = Cell(row, column, order.Currency);
                    var cell = table.Cell().Border(0.5f).BorderColor(Line).Padding(3);
                    cell = numeric ? cell.AlignCenter() : column.Direction == TextDirection.Rtl ? cell.AlignRight() : cell;
                    cell.Text(t => Directed(t.Span(value), numeric ? TextDirection.Ltr : column.Direction));
                }
            }
        });
    }

    private static void Totals(IContainer container, SupplierOrderResponse order)
    {
        var t = order.Totals;
        container.AlignRight().Width(8, Unit.Centimetre).Element(Box).Column(lines =>
        {
            lines.Spacing(2);
            lines.Item().Element(c => Total(c, "عدد الأصناف", "Item count", Quantity(t.ItemCount)));
            lines.Item().Element(c => Total(c, "المجموع", "Sum", Money(t.Sum, order.Currency)));
            lines.Item().Element(c => Total(c, "الضريبة", "Tax", Money(t.Tax, order.Currency)));
            lines.Item().Element(c => Total(c, "الحسم", "Discount", Money(t.Discount, order.Currency)));
            lines.Item().BorderTop(0.75f).BorderColor(Ink).PaddingTop(2)
                .Element(c => Total(c, "الإجمالي", "Total", $"{Money(t.Total, order.Currency)} {order.Currency}", strong: true));
            if (t.OtherTotal is { } other)
            {
                var label = t.OtherCurrency == SupplierOrderRules.Lbp ? ("بالليرة", "In LBP") : ("بالدولار", "In USD");
                lines.Item().Element(c => Total(c, label.Item1, label.Item2, $"{Money(other, t.OtherCurrency)} {t.OtherCurrency}"));
            }
        });
    }

    private static void Words(IContainer container, SupplierOrderResponse order)
        => container.Element(Box).Column(words =>
        {
            words.Spacing(3);
            words.Item().Text(t => t.Span("مبلغ وقدره · An amount of").FontSize(7.5f).FontColor(Muted));
            words.Item().AlignRight().Text(t => t.Span(order.AmountInWords.Arabic).DirectionFromRightToLeft().Bold());
            words.Item().Text(t => t.Span(order.AmountInWords.English).DirectionFromLeftToRight().Bold());
        });

    private static IContainer Box(IContainer container) => container.Border(0.75f).BorderColor(Line).Padding(6);

    /// <summary>A value with its Arabic and English names over it.</summary>
    private static void Labelled(IContainer container, string? arabic, string? english, string value, TextDirection direction, bool strong = false)
        => container.Column(item =>
        {
            item.Item().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Muted));
                if (!string.IsNullOrWhiteSpace(arabic))
                {
                    t.Span(arabic).DirectionFromRightToLeft();
                }

                if (!string.IsNullOrWhiteSpace(arabic) && !string.IsNullOrWhiteSpace(english))
                {
                    t.Span(" · ");
                }

                if (!string.IsNullOrWhiteSpace(english))
                {
                    t.Span(english).DirectionFromLeftToRight();
                }
            });
            var line = direction == TextDirection.Rtl ? item.Item().AlignRight() : item.Item();
            line.Text(t =>
            {
                var span = Directed(t.Span(value), direction);
                if (strong)
                {
                    span.Bold();
                }
            });
        });

    private static void Total(IContainer container, string arabic, string english, string value, bool strong = false)
        => container.Row(row =>
        {
            row.RelativeItem().Text(t =>
            {
                t.Span(english).DirectionFromLeftToRight();
                t.Span(" · ").FontColor(Muted);
                t.Span(arabic).DirectionFromRightToLeft();
                if (strong)
                {
                    t.DefaultTextStyle(s => s.Bold());
                }
            });
            row.AutoItem().AlignRight().Text(t =>
            {
                var span = t.Span(value).DirectionFromLeftToRight();
                if (strong)
                {
                    span.Bold();
                }
            });
        });

    private static TextSpanDescriptor Directed(TextSpanDescriptor span, TextDirection direction) => direction switch
    {
        TextDirection.Rtl => span.DirectionFromRightToLeft(),
        TextDirection.Ltr => span.DirectionFromLeftToRight(),
        _ => span.DirectionAuto(),
    };

    /// <summary>What a row shows in a column, and whether it is a number (centred, left to right).</summary>
    private static (string Value, bool Numeric) Cell(SupplierOrderRow row, SupplierOrderColumn column, string currency) => column.Kind switch
    {
        SupplierOrderColumnKind.Quantity => (row.Quantity is { } q ? Quantity(q) : "", true),
        SupplierOrderColumnKind.UnitPrice => (row.UnitPrice is { } p ? Price(p) : "", true),
        SupplierOrderColumnKind.Discount => (row.Discount is { } d ? Plain(d) : "", true),
        SupplierOrderColumnKind.Amount => (row.Amount is { } a ? Money(a, currency) : "", true),
        SupplierOrderColumnKind.Number => (row.Cells.GetValueOrDefault(column.Id) ?? "", true),
        _ => (row.Cells.GetValueOrDefault(column.Id) ?? "", false),
    };

    private static string Money(decimal amount, string currency)
        => amount.ToString(currency == SupplierOrderRules.Lbp ? "#,##0" : "#,##0.00", Invariant);

    private static string Quantity(decimal value) => value.ToString("#,##0.###", Invariant);

    private static string Plain(decimal value) => value.ToString("0.####", Invariant);

    /// <summary>A unit price with commas between the thousands, as the amounts have, and its decimals as typed.</summary>
    private static string Price(decimal value) => value.ToString("#,##0.####", Invariant);

    /// <summary>The width between the page's margins (A4 less 1.5 cm a side), in points.</summary>
    private const float TableWidthPt = (21f - 3f) / 2.54f * 72f;

    /// <summary>
    /// About how wide a word is set in bold at <paramref name="size"/> points: a Latin letter or digit at 0.6 of the size,
    /// an Arabic one at 0.85 (Noto Sans Arabic's letters run wider than Lato's), each kept on the generous side.
    /// </summary>
    public static float WordWidth(string word, float size)
        => word.Sum(ch => ch is >= '\u0600' and <= '\u06FF' ? 0.85f : 0.6f) * size;

    /// <summary>
    /// Each column's share of the table: its own width, widened where its longest word (in its names or its values)
    /// would not fit, so no word is broken in two. The others give up the room in proportion. Words are measured with
    /// <see cref="WordWidth"/>.
    /// </summary>
    public static IReadOnlyList<float> ColumnWidths(SupplierOrderResponse order, float tableWidthPt)
    {
        var columns = order.Content.Columns;
        var shares = columns.Select(c => (float)Math.Max(c.Width, 0.1m)).ToArray();
        var needed = columns.Select(c =>
        {
            var words = new[] { c.LabelAr, c.LabelEn }.Select(l => (Text: l, Size: 8f))
                .Concat(order.Content.Rows.Select(r => (Text: (string?)Cell(r, c, order.Currency).Value, Size: 9f)));
            var longest = words.SelectMany(w => (w.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => WordWidth(t, w.Size)))
                .DefaultIfEmpty(0).Max();
            // the cell's padding and borders
            return longest + 8f;
        }).ToArray();

        // widen what is too narrow, then share out the rest again, a few times over: each widening takes room from the others
        for (var pass = 0; pass < 5; pass++)
        {
            var total = shares.Sum();
            var narrow = Enumerable.Range(0, shares.Length).Where(i => shares[i] / total * tableWidthPt < needed[i]).ToList();
            if (narrow.Count == 0)
            {
                break;
            }

            var fixedPt = narrow.Sum(i => needed[i]);
            if (fixedPt >= tableWidthPt)
            {
                // the words can't all fit side by side: keep the widths asked for and let the longest wrap
                return columns.Select(c => (float)c.Width).ToList();
            }

            var restShares = Enumerable.Range(0, shares.Length).Where(i => !narrow.Contains(i)).Sum(i => shares[i]);
            var perPt = restShares / (tableWidthPt - fixedPt);
            foreach (var i in narrow)
            {
                shares[i] = needed[i] * perPt;
            }
        }

        return shares;
    }

    private static string CurrencyName(string currency) => currency == SupplierOrderRules.Lbp ? "ليرة لبنانية · LBP" : "دولار أمريكي · USD";
}
