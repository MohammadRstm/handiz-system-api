using System.Globalization;
using ID_Indetails.api.Business.Reports;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.DTO.Response.Reports;
using MigraDoc.DocumentObjectModel;
using static ID_Indetails.api.Services.Documents.Implementation.ReportParts;

namespace ID_Indetails.api.Services.Documents.Implementation;

/// <summary>One business in the month, beside the month before.</summary>
public sealed record ReportBusiness(string Name, DomainOverviewResponse Now, DomainOverviewResponse? Before, decimal Earned);

/// <summary>A project's money in the month: what was received, what it cost, and the difference.</summary>
public sealed record ReportProject(string Title, string Business, decimal Received, decimal Cost, decimal Profit);

/// <summary>A month's cash beside what the projects' progress earned in it (an estimate).</summary>
public sealed record ReportEarned(DateOnly Month, decimal Collected, decimal Earned);

/// <summary>
/// Everything the monthly company report shows, gathered by <c>MonthlyReportService</c> from the company overview and
/// the businesses' money: nothing is counted here.
/// </summary>
/// <param name="Trend">Up to 13 whole months ending with this one, oldest first.</param>
/// <param name="Billing">Design's billing: what clients owe stands as of the day the report is made.</param>
public sealed record MonthlyReport(
    DateOnly Month,
    bool InProgress,
    DateOnly Today,
    CompanyOverviewResponse Now,
    CompanyOverviewResponse Before,
    CompanyOverviewResponse YearToDate,
    IReadOnlyList<CompanyMonthResponse> Trend,
    IReadOnlyList<ReportBusiness> Businesses,
    IReadOnlyList<ReportEarned> EarnedByMonth,
    IReadOnlyList<ReportProject> Projects,
    FinanceBillingResponse Billing,
    IReadOnlyList<MoneyAttentionResponse> Overdue,
    UtilizationResponse? Hours,
    IReadOnlyList<PersonCostResponse> TopLabour,
    IReadOnlyList<string> Insights,
    IReadOnlyList<string> Watch);

/// <summary>
/// The monthly company report: a summary with the month's findings and a 13-month chart, the profit and loss beside the
/// month before and the yearly average, the two businesses and their projects, then cash and what clients owe. Black
/// and white, for printing. Internal: it carries pay and every business's money, so it has no watermark.
/// </summary>
public static class MonthlyReportPdf
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static byte[] Render(MonthlyReport r, Letterhead head)
    {
        var month = r.Month.ToString("MMMM yyyy", Invariant);
        var (document, section) = PdfLayout.NewDocument($"Monthly report · {month}", $"{head.CompanyName} · Internal: monthly report");
        PdfLayout.AddLetterhead(section, head, "Monthly report", month);

        // the summary has a page to itself; the rest flows, each heading kept with what follows it
        Summary(section, r, month);
        section.AddPageBreak();
        ProfitAndLoss(section, r);
        Businesses(section, r);
        Cash(section, r);
        return PdfLayout.Render(document);
    }

    private static void Summary(Section section, MonthlyReport r, string month)
    {
        var now = r.Now;
        PdfLayout.AddTitle(section, $"{month} at a glance",
            (r.InProgress ? $"In progress, to {PdfLayout.Date(r.Today)}. " : "") + "Both businesses together, in US dollars. Revenue is cash received, net of TVA.");
        PdfLayout.AddFactGrid(section,
        [
            new("Revenue", Whole(now.Revenue), ChangeNote(now.Revenue, r.Before.Revenue)),
            new("Gross profit", Whole(now.GrossProfit), Margin(now.GrossProfit, now.Revenue)),
            new("Net profit", Whole(now.NetProfit), $"{Margin(now.NetProfit, now.Revenue)} · {ChangeNote(now.NetProfit, r.Before.NetProfit)}"),
            new("Clients owe", Whole(r.Billing.Position.Outstanding), $"{Whole(r.Billing.Position.Overdue)} overdue"),
        ]);

        PdfLayout.AddHeading(section, "What stood out");
        var at = 1;
        foreach (var line in r.Insights)
        {
            var paragraph = section.AddParagraph($"{at++}.  {line}");
            paragraph.Format.SpaceAfter = Unit.FromPoint(5);
            paragraph.Format.LeftIndent = Unit.FromCentimeter(0.5);
            paragraph.Format.FirstLineIndent = Unit.FromCentimeter(-0.5);
        }

        if (r.Trend.Count > 1)
        {
            PdfLayout.AddHeading(section, $"The last {r.Trend.Count} months: revenue (bars) and net profit (line)");
            TrendChart(section, r.Trend);
        }
    }

    private static void ProfitAndLoss(Section section, MonthlyReport r)
    {
        var now = r.Trend.Count > 0 ? r.Trend[^1] : null;
        var before = r.Trend.Count > 1 ? r.Trend[^2] : null;
        PdfLayout.AddTitle(section, "Profit and loss", "The month beside the one before and the average month of the trend. Costs are shown as money out.");
        var table = PdfLayout.AddTable(section,
            new TableColumn("", 6.4), new TableColumn(r.Month.ToString("MMMM", Invariant), 2.75, true),
            new TableColumn(r.Month.AddMonths(-1).ToString("MMMM", Invariant), 2.75, true), new TableColumn("Change", 2.5, true),
            new TableColumn("Monthly average", 3.0, true));

        PdfLayout.AddGroupRow(table, "Revenue (cash received, net of TVA)");
        foreach (var business in r.Businesses)
        {
            Line(table, "    " + business.Name, business.Now.Revenue, business.Before?.Revenue ?? 0, null);
        }

        Line(table, "Total revenue", r.Now.Revenue, r.Before.Revenue, Average(r, m => m.Revenue), strong: true);
        PdfLayout.AddGroupRow(table, "Direct costs");
        Line(table, "    Design labour", Cost(now, m => m.Labour), Cost(before, m => m.Labour), Average(r, m => m.Labour), cost: true);
        Line(table, "    Project expenses", Cost(now, m => m.Expenses), Cost(before, m => m.Expenses), Average(r, m => m.Expenses), cost: true);
        Line(table, "    Site materials", Cost(now, m => m.Materials), Cost(before, m => m.Materials), Average(r, m => m.Materials), cost: true);
        Line(table, "    Ground labour", Cost(now, m => m.GroundLabour), Cost(before, m => m.GroundLabour), Average(r, m => m.GroundLabour), cost: true);
        Line(table, "Gross profit", r.Now.GrossProfit, r.Before.GrossProfit, Average(r, m => m.ProfitBeforeOverhead), strong: true);
        PdfLayout.AddGroupRow(table, "Company expenses");
        Line(table, "    Salaries (admins, site staff)", r.Now.FixedSalaries, r.Before.FixedSalaries, Average(r, m => m.FixedSalaries), cost: true);
        Line(table, "    Paid leave and holidays", r.Now.PaidLeave, r.Before.PaidLeave, Average(r, m => m.PaidLeave), cost: true);
        Line(table, "    Overtime premium", r.Now.OvertimePremium, r.Before.OvertimePremium, Average(r, m => m.OvertimePremium), cost: true);
        Line(table, "    Overhead", r.Now.Overhead, r.Before.Overhead, Average(r, m => m.Overhead), cost: true);
        Line(table, "    One-off expenses", r.Now.OneOffExpenses, r.Before.OneOffExpenses, Average(r, m => m.OneOffExpenses), cost: true);
        Line(table, "    Advances written off", r.Now.AdvanceWriteOffs, r.Before.AdvanceWriteOffs, Average(r, m => m.AdvanceWriteOffs), cost: true);
        Line(table, "    Advertising", r.Now.Advertising, r.Before.Advertising, Average(r, m => m.Advertising), cost: true);
        Line(table, "    AI media (Higgsfield)", r.Now.AiMedia, r.Before.AiMedia, Average(r, m => m.AiMedia), cost: true);
        var net = Line(table, "Net profit", r.Now.NetProfit, r.Before.NetProfit, Average(r, m => m.NetProfit), strong: true);
        net.Borders.Top.Color = Colors.Black;
        net.Borders.Top.Width = 1;

        if (r.EarnedByMonth.Count > 0)
        {
            PdfLayout.AddHeading(section, "Collected and earned by progress");
            var earned = PdfLayout.AddTable(section,
                new TableColumn("Month", 4.4), new TableColumn("Collected", 4.0, true), new TableColumn("Earned by progress", 4.5, true),
                new TableColumn("Difference", 4.5, true));
            foreach (var m in r.EarnedByMonth)
            {
                PdfLayout.AddRow(earned, m.Month == r.Month, m.Month.ToString("MMMM yyyy", Invariant), Whole(m.Collected), Whole(m.Earned), Signed(m.Earned - m.Collected));
            }

            PdfLayout.AddNote(section,
                "Earned by progress is an estimate: each client project's agreed value times how far past its furthest progress so far it moved in the month. " +
                "A positive difference is work done but not yet paid for; a negative one, payments ahead of the work.");
        }

        var y = r.YearToDate;
        PdfLayout.AddHeading(section, $"Year to date ({r.Month.Year}, January to {r.Month.ToString("MMMM", Invariant)})");
        var lossMonths = r.Trend.Where(m => m.Month.Year == r.Month.Year && m.NetProfit < 0).ToList();
        PdfLayout.AddFactGrid(section,
        [
            new("Revenue", Whole(y.Revenue)),
            new("Gross profit", Whole(y.GrossProfit), Margin(y.GrossProfit, y.Revenue)),
            new("Company expenses", Whole(y.Expenses)),
            new("Net profit", Whole(y.NetProfit), $"{Margin(y.NetProfit, y.Revenue)} · {lossMonths.Count} month{(lossMonths.Count == 1 ? "" : "s")} at a loss"),
        ]);
    }

    private static void Businesses(Section section, MonthlyReport r)
    {
        PdfLayout.AddHeading(section, "The two businesses");
        var table = PdfLayout.AddTable(section,
            new TableColumn("", 4.4), new TableColumn("Revenue", 2.6, true), new TableColumn("Cost", 2.6, true), new TableColumn("Profit", 2.6, true),
            new TableColumn("Margin", 2.4, true), new TableColumn("Earned", 2.8, true));
        foreach (var b in r.Businesses)
        {
            var row = PdfLayout.AddRow(table, true, b.Name, Whole(b.Now.Revenue), Whole(b.Now.Cost), Whole(b.Now.Profit), MarginOf(b.Now.Margin), Whole(b.Earned));
            PdfLayout.AddCellNote(row, 0,
                $"{b.Now.ProjectsWithActivity} project{(b.Now.ProjectsWithActivity == 1 ? "" : "s")} · {b.Now.People} {(b.Now.People == 1 ? "person" : "people")}"
                + (b.Before is { } before ? $" · margin {MarginOf(before.Margin)} the month before" : ""));
        }

        if (r.Projects.Count > 0)
        {
            PdfLayout.AddHeading(section, "Projects in the month");
            var projects = PdfLayout.AddTable(section,
                new TableColumn("Project", 6.6), new TableColumn("Business", 2.4), new TableColumn("Received", 2.8, true),
                new TableColumn("Cost", 2.8, true), new TableColumn("Profit", 2.8, true));
            foreach (var p in r.Projects)
            {
                PdfLayout.AddRow(projects, false, p.Title, p.Business, Whole(p.Received), Whole(p.Cost), Signed(p.Profit));
            }

            PdfLayout.AddNote(section, "A project's month: payments received in it, against what it cost in it. A loss here is often materials bought ahead of a payment.");
        }

        if (r.Hours is { } hours && hours.Total.ExpectedMinutes > 0)
        {
            PdfLayout.AddHeading(section, "Design team: hours");
            var depts = PdfLayout.AddTable(section,
                new TableColumn("Department", 5.4), new TableColumn("People", 1.8, true), new TableColumn("Logged", 2.6, true),
                new TableColumn("Expected", 2.6, true), new TableColumn("Utilisation", 2.6, true), new TableColumn("Overtime", 2.4, true));
            foreach (var d in hours.Departments)
            {
                PdfLayout.AddRow(depts, false, d.Name, d.People.ToString(Invariant), Hours(d.Hours.LoggedMinutes), Hours(d.Hours.ExpectedMinutes),
                    MarginOf(d.Hours.Utilization), Hours(d.Hours.OvertimeMinutes));
            }

            var t = hours.Total;
            PdfLayout.AddRow(depts, true, "All", hours.Departments.Sum(d => d.People).ToString(Invariant), Hours(t.LoggedMinutes), Hours(t.ExpectedMinutes),
                MarginOf(t.Utilization), Hours(t.OvertimeMinutes));
            KeepTogether(depts);
        }

        if (r.TopLabour.Count > 0)
        {
            PdfLayout.AddHeading(section, "Highest Design labour cost");
            var people = PdfLayout.AddTable(section, new TableColumn("Person", 9.4), new TableColumn("Hours", 4.0, true), new TableColumn("Cost", 4.0, true));
            foreach (var p in r.TopLabour)
            {
                PdfLayout.AddRow(people, false, p.Name, Hours(p.Minutes), Whole(p.Usd));
            }

            KeepTogether(people);
        }
    }

    private static void Cash(Section section, MonthlyReport r)
    {
        var position = r.Billing.Position;
        PdfLayout.AddHeading(section, $"Cash and what clients owe (Design's invoices, as of {PdfLayout.Date(r.Today)})");
        var months = r.Billing.Monthly.Where(m => m.Month <= r.Month).TakeLast(6).ToList();
        if (months.Count > 0)
        {
            PdfLayout.AddHeading(section, "Invoiced and collected");
            var table = PdfLayout.AddTable(section, new TableColumn("Month", 5.4), new TableColumn("Invoiced", 4.0, true), new TableColumn("Collected", 4.0, true),
                new TableColumn("Difference", 4.0, true));
            foreach (var m in months)
            {
                PdfLayout.AddRow(table, m.Month == r.Month, m.Month.ToString("MMMM yyyy", Invariant), Whole(m.Invoiced), Whole(m.Collected), Signed(m.Collected - m.Invoiced));
            }
        }

        PdfLayout.AddHeading(section, "What clients owe, by how late it is");
        var aging = PdfLayout.AddTable(section, new TableColumn("Age", 5.4), new TableColumn("Invoices", 3.0, true), new TableColumn("Amount", 4.5, true),
            new TableColumn("Share", 4.5, true));
        var owed = r.Billing.Aging.Sum(a => a.Amount);
        foreach (var a in r.Billing.Aging)
        {
            PdfLayout.AddRow(aging, false, AgeLabel(a), a.Count.ToString(Invariant), Whole(a.Amount), owed == 0 ? "-" : MonthlyReportRules.Pct(a.Amount / owed, 0));
        }

        KeepTogether(aging);

        PdfLayout.AddTotals(section,
            new TotalRow("Owed in all", Whole(position.Outstanding)),
            new TotalRow("Overdue", Whole(position.Overdue)),
            new TotalRow("Agreed, not invoiced yet", Whole(position.NotYetInvoiced), true));

        if (r.Overdue.Count > 0)
        {
            PdfLayout.AddHeading(section, "Overdue invoices to chase");
            var overdue = PdfLayout.AddTable(section, new TableColumn("Project", 4.8), new TableColumn("Client", 4.6), new TableColumn("Invoice", 3.0),
                new TableColumn("Overdue", 2.2, true), new TableColumn("Amount", 2.8, true));
            foreach (var a in r.Overdue)
            {
                PdfLayout.AddRow(overdue, false, a.ProjectTitle, a.ClientName ?? "-", a.InvoiceNumber ?? "-", $"{a.DaysOverdue ?? 0} days", Whole(a.Amount ?? 0));
            }
        }

        if (r.Watch.Count > 0)
        {
            PdfLayout.AddHeading(section, "To watch next month");
            foreach (var line in r.Watch)
            {
                var paragraph = section.AddParagraph("•  " + line);
                paragraph.Format.SpaceAfter = Unit.FromPoint(4);
                paragraph.Format.LeftIndent = Unit.FromCentimeter(0.4);
                paragraph.Format.FirstLineIndent = Unit.FromCentimeter(-0.4);
            }
        }

        PdfLayout.AddNote(section,
            "How these figures are counted: revenue is cash received in the month, net of TVA, converted to US dollars at each day's rate. " +
            "Costs are those dated in the month; salaries of admins and site staff are company costs, while Design hours are costed to their projects. " +
            "Amounts with no exchange rate for their day are left out of the totals.", 14);
    }

    private static MigraDoc.DocumentObjectModel.Tables.Row Line(
        MigraDoc.DocumentObjectModel.Tables.Table table, string label, decimal now, decimal before, decimal? average, bool strong = false, bool cost = false)
        => PdfLayout.AddRow(table, strong, label, cost ? Out(now) : Whole(now), cost ? Out(before) : Whole(before), ChangeText(now, before, cost),
            average is { } a ? (cost ? Out(a) : Whole(a)) : "-");

    private static decimal Cost(CompanyMonthResponse? month, Func<CompanyMonthResponse, decimal> pick) => month is null ? 0 : pick(month);

    private static decimal? Average(MonthlyReport r, Func<CompanyMonthResponse, decimal> pick)
        => r.Trend.Count == 0 ? null : Math.Round(r.Trend.Average(pick), 2);

}
