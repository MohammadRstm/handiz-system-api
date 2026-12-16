using System.Globalization;
using ID_Indetails.api.Business.Reports;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.DTO.Response.Reports;
using MigraDoc.DocumentObjectModel;
using static ID_Indetails.api.Services.Documents.Implementation.ReportParts;

namespace ID_Indetails.api.Services.Documents.Implementation;

/// <summary>A business's money over one quarter (or the year), with what its projects' progress earned.</summary>
public sealed record QuarterMoney(string Label, decimal Received, decimal Cost, decimal Profit, decimal? Margin, decimal Earned);

/// <summary>A business over the year, quarter by quarter, then the year itself.</summary>
public sealed record AnnualBusiness(string Name, IReadOnlyList<QuarterMoney> Quarters, QuarterMoney Year);

/// <summary>A client's money over the year, from its projects: received, profit, and how many projects had money.</summary>
public sealed record AnnualClient(string Name, decimal Received, decimal Profit, int Projects);

/// <summary>Design's hours in one month of the year.</summary>
public sealed record AnnualHours(DateOnly Month, UtilizationTotalsResponse Hours);

/// <summary>
/// Everything the annual company report shows, gathered by <c>AnnualReportService</c> from the company overview and
/// the businesses' money: nothing is counted here.
/// </summary>
/// <param name="To">The last day counted: the 31st of December, or today for the year in progress.</param>
/// <param name="LastYear">The same months of last year; null when the app has no revenue for them.</param>
/// <param name="Months">The year's whole months, up to this one while the year is in progress.</param>
/// <param name="Billing">Design's billing: what clients owe stands as of the day the report is made.</param>
/// <param name="Book">The company's cash book for the year; null before it starts (2027) or while the year has no opening.</param>
public sealed record AnnualReport(
    int Year,
    bool InProgress,
    DateOnly To,
    DateOnly Today,
    CompanyOverviewResponse Now,
    IReadOnlyList<CompanyMonthResponse>? LastYear,
    IReadOnlyList<CompanyMonthResponse> Months,
    IReadOnlyList<AnnualBusiness> Businesses,
    IReadOnlyList<ReportProject> Projects,
    IReadOnlyList<AnnualClient> Clients,
    IReadOnlyList<AnnualHours> Hours,
    IReadOnlyList<PersonCostResponse> TopLabour,
    FinanceBillingResponse Billing,
    IReadOnlyList<MoneyAttentionResponse> Overdue,
    IReadOnlyList<string> Insights,
    IReadOnlyList<string> FollowUps,
    CashBook? Book);

/// <summary>
/// The annual company report: a summary with the year's findings and its months in a chart; the year month by month and
/// quarter by quarter, and against last year; the businesses by quarter; the year's projects and clients; Design's
/// hours; then cash and what clients owe; last, from 2027, the company's cash book. Black and white, for printing; internal, so it has no watermark.
/// </summary>
public static class AnnualReportPdf
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static byte[] Render(AnnualReport r, Letterhead head)
    {
        var name = AnnualReportRules.Name(r.Year, r.InProgress);
        var (document, section) = PdfLayout.NewDocument($"Annual report · {name}", $"{head.CompanyName} · Internal: annual report");
        PdfLayout.AddLetterhead(section, head, "Annual report", name);

        Summary(section, r, name);
        section.AddPageBreak();
        MonthByMonth(section, r);
        Businesses(section, r);
        ProjectsAndClients(section, r);
        People(section, r);
        Cash(section, r);
        CompanyCash(section, r);
        return PdfLayout.Render(document);
    }

    private static void Summary(Section section, AnnualReport r, string name)
    {
        var (revenue, gross, net) = (r.Months.Sum(m => m.Revenue), r.Months.Sum(m => m.ProfitBeforeOverhead), r.Months.Sum(m => m.NetProfit));
        PdfLayout.AddTitle(section, $"{name} at a glance",
            (r.InProgress ? $"January 1 to {PdfLayout.Date(r.To)}. " : "") + "Both businesses together, in US dollars. Revenue is cash received, net of TVA.");
        PdfLayout.AddFactGrid(section,
        [
            new("Revenue", Whole(revenue), r.LastYear is { } ly ? ChangeNote(revenue, ly.Sum(m => m.Revenue)).Replace("the month before", "last year") : "No last year to compare"),
            new("Gross profit", Whole(gross), Margin(gross, revenue)),
            new("Net profit", Whole(net), Margin(net, revenue)),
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

        if (r.Months.Count > 1)
        {
            PdfLayout.AddHeading(section, "The year's months: revenue (bars) and net profit (line)");
            TrendChart(section, r.Months);
        }
    }

    private static void MonthByMonth(Section section, AnnualReport r)
    {
        PdfLayout.AddTitle(section, "The year month by month", "Direct costs are labour, project expenses, site materials and ground labour; company expenses are salaries, leave, overhead and one-offs.");
        var table = PdfLayout.AddTable(section,
            new TableColumn("Month", 3.0), new TableColumn("Revenue", 2.5, true), new TableColumn("Direct costs", 2.5, true), new TableColumn("Gross profit", 2.4, true),
            new TableColumn("Company exp.", 2.4, true), new TableColumn("Net profit", 2.4, true), new TableColumn("Margin", 2.2, true));
        foreach (var m in r.Months)
        {
            PdfLayout.AddRow(table, false, m.Month.ToString("MMMM", Invariant), Whole(m.Revenue), Out(Direct(m)), Whole(m.ProfitBeforeOverhead), Out(Company(m)),
                Signed(m.NetProfit), m.Revenue == 0 ? "-" : MonthlyReportRules.Pct(m.NetProfit / m.Revenue));
        }

        var (revenue, net) = (r.Months.Sum(m => m.Revenue), r.Months.Sum(m => m.NetProfit));
        PdfLayout.AddRow(table, true, "Year", Whole(revenue), Out(r.Months.Sum(Direct)), Whole(r.Months.Sum(m => m.ProfitBeforeOverhead)), Out(r.Months.Sum(Company)),
            Signed(net), revenue == 0 ? "-" : MonthlyReportRules.Pct(net / revenue));

        var quarters = r.Months.GroupBy(m => (m.Month.Month - 1) / 3 + 1).ToList();
        if (quarters.Count > 1)
        {
            PdfLayout.AddHeading(section, "Profit and loss by quarter");
            var columns = new List<TableColumn> { new("", 17.4 - 2.4 * (quarters.Count + 1)) };
            columns.AddRange(quarters.Select(q => new TableColumn($"Q{q.Key}", 2.4, true)));
            columns.Add(new TableColumn("Year", 2.4, true));
            var byQuarter = PdfLayout.AddTable(section, [.. columns]);
            void QuarterLine(string label, Func<CompanyMonthResponse, decimal> pick, bool cost = false, bool strong = false)
            {
                var cells = new List<string?> { label };
                cells.AddRange(quarters.Select(q => cost ? Out(q.Sum(pick)) : Whole(q.Sum(pick))));
                cells.Add(cost ? Out(r.Months.Sum(pick)) : Whole(r.Months.Sum(pick)));
                PdfLayout.AddRow(byQuarter, strong, [.. cells]);
            }

            QuarterLine("Revenue", m => m.Revenue, strong: true);
            QuarterLine("    Design labour", m => m.Labour, cost: true);
            QuarterLine("    Project expenses", m => m.Expenses, cost: true);
            QuarterLine("    Site materials", m => m.Materials, cost: true);
            QuarterLine("    Ground labour", m => m.GroundLabour, cost: true);
            QuarterLine("Gross profit", m => m.ProfitBeforeOverhead, strong: true);
            QuarterLine("    Salaries (admins, site staff)", m => m.FixedSalaries, cost: true);
            QuarterLine("    Paid leave and holidays", m => m.PaidLeave, cost: true);
            QuarterLine("    Overtime premium", m => m.OvertimePremium, cost: true);
            QuarterLine("    Overhead", m => m.Overhead, cost: true);
            QuarterLine("    One-off expenses", m => m.OneOffExpenses, cost: true);
            QuarterLine("    Advances written off", m => m.AdvanceWriteOffs, cost: true);
            QuarterLine("    AI media (Higgsfield)", m => m.AiMedia, cost: true);
            QuarterLine("Net profit", m => m.NetProfit, strong: true);
        }

        PdfLayout.AddHeading(section, r.InProgress ? $"Against the same span of {r.Year - 1}" : $"Against {r.Year - 1}");
        if (r.LastYear is not { } last)
        {
            PdfLayout.AddNote(section, $"The app has figures for too few months of {r.Year - 1} to compare with: the comparison starts once a whole year is in it.", 0);
            return;
        }

        var vs = PdfLayout.AddTable(section, new TableColumn("", 6.9), new TableColumn(r.Year.ToString(Invariant), 3.5, true),
            new TableColumn((r.Year - 1).ToString(Invariant), 3.5, true), new TableColumn("Change", 3.5, true));
        void Versus(string label, decimal now, decimal before, bool cost = false, bool strong = false)
            => PdfLayout.AddRow(vs, strong, label, cost ? Out(now) : Whole(now), cost ? Out(before) : Whole(before), ChangeText(now, before, cost));
        Versus("Revenue", r.Months.Sum(m => m.Revenue), last.Sum(m => m.Revenue), strong: true);
        Versus("Direct costs", r.Months.Sum(Direct), last.Sum(Direct), cost: true);
        Versus("Gross profit", r.Months.Sum(m => m.ProfitBeforeOverhead), last.Sum(m => m.ProfitBeforeOverhead), strong: true);
        Versus("Company expenses", r.Months.Sum(Company), last.Sum(Company), cost: true);
        Versus("Net profit", r.Months.Sum(m => m.NetProfit), last.Sum(m => m.NetProfit), strong: true);
        KeepTogether(vs);
    }

    private static void Businesses(Section section, AnnualReport r)
    {
        foreach (var b in r.Businesses)
        {
            PdfLayout.AddHeading(section, $"{b.Name} by quarter");
            var table = PdfLayout.AddTable(section,
                new TableColumn("Quarter", 3.4), new TableColumn("Received", 2.8, true), new TableColumn("Cost", 2.8, true), new TableColumn("Profit", 2.8, true),
                new TableColumn("Margin", 2.4, true), new TableColumn("Earned", 3.2, true));
            foreach (var q in b.Quarters.Append(b.Year))
            {
                PdfLayout.AddRow(table, q == b.Year, q.Label, Whole(q.Received), Whole(q.Cost), Signed(q.Profit), MarginOf(q.Margin), Whole(q.Earned));
            }

            KeepTogether(table);
        }

        PdfLayout.AddNote(section, "Earned is an estimate: each client project's agreed value times how far past its furthest progress so far it moved in the span.");
    }

    private static void ProjectsAndClients(Section section, AnnualReport r)
    {
        if (r.Projects.Count > 0)
        {
            PdfLayout.AddHeading(section, "Projects of the year");
            var projects = PdfLayout.AddTable(section,
                new TableColumn("Project", 6.6), new TableColumn("Business", 2.4), new TableColumn("Received", 2.8, true),
                new TableColumn("Cost", 2.8, true), new TableColumn("Profit", 2.8, true));
            foreach (var p in r.Projects)
            {
                PdfLayout.AddRow(projects, false, p.Title, p.Business, Whole(p.Received), Whole(p.Cost), Signed(p.Profit));
            }

            PdfLayout.AddNote(section, "The projects that left the most over the year, and any that cost more than they brought in.");
        }

        if (r.Clients.Count > 0)
        {
            PdfLayout.AddHeading(section, "Clients of the year");
            var clients = PdfLayout.AddTable(section, new TableColumn("Client", 8.4), new TableColumn("Projects", 2.2, true), new TableColumn("Received", 3.4, true),
                new TableColumn("Profit", 3.4, true));
            foreach (var c in r.Clients)
            {
                PdfLayout.AddRow(clients, false, c.Name, c.Projects.ToString(Invariant), Whole(c.Received), Signed(c.Profit));
            }

            KeepTogether(clients);
        }
    }

    private static void People(Section section, AnnualReport r)
    {
        var counted = r.Hours.Where(h => h.Hours.ExpectedMinutes > 0).ToList();
        if (counted.Count > 0)
        {
            PdfLayout.AddHeading(section, "Design team: hours by month");
            var table = PdfLayout.AddTable(section, new TableColumn("Month", 4.4), new TableColumn("Logged", 3.2, true), new TableColumn("Expected", 3.2, true),
                new TableColumn("Utilisation", 3.4, true), new TableColumn("Overtime", 3.2, true));
            foreach (var h in counted)
            {
                PdfLayout.AddRow(table, false, h.Month.ToString("MMMM", Invariant), Hours(h.Hours.LoggedMinutes), Hours(h.Hours.ExpectedMinutes),
                    MarginOf(h.Hours.Utilization), Hours(h.Hours.OvertimeMinutes));
            }

            var logged = counted.Sum(h => h.Hours.LoggedMinutes);
            var expected = counted.Sum(h => h.Hours.ExpectedMinutes);
            PdfLayout.AddRow(table, true, "Year", Hours(logged), Hours(expected), MarginOf(expected == 0 ? null : (decimal)logged / expected),
                Hours(counted.Sum(h => h.Hours.OvertimeMinutes)));
            KeepTogether(table);
        }

        if (r.TopLabour.Count > 0)
        {
            PdfLayout.AddHeading(section, "Highest Design labour cost over the year");
            var people = PdfLayout.AddTable(section, new TableColumn("Person", 9.4), new TableColumn("Hours", 4.0, true), new TableColumn("Cost", 4.0, true));
            foreach (var p in r.TopLabour)
            {
                PdfLayout.AddRow(people, false, p.Name, Hours(p.Minutes), Whole(p.Usd));
            }

            KeepTogether(people);
        }
    }

    private static void Cash(Section section, AnnualReport r)
    {
        var position = r.Billing.Position;
        PdfLayout.AddHeading(section, $"Cash and what clients owe (Design's invoices, as of {PdfLayout.Date(r.Today)})");
        var months = r.Billing.Monthly.Where(m => m.Month.Year == r.Year && m.Month <= r.To).ToList();
        if (months.Count > 0)
        {
            var table = PdfLayout.AddTable(section, new TableColumn("Month", 5.4), new TableColumn("Invoiced", 4.0, true), new TableColumn("Collected", 4.0, true),
                new TableColumn("Difference", 4.0, true));
            foreach (var m in months)
            {
                PdfLayout.AddRow(table, false, m.Month.ToString("MMMM", Invariant), Whole(m.Invoiced), Whole(m.Collected), Signed(m.Collected - m.Invoiced));
            }

            PdfLayout.AddRow(table, true, "Year", Whole(months.Sum(m => m.Invoiced)), Whole(months.Sum(m => m.Collected)),
                Signed(months.Sum(m => m.Collected - m.Invoiced)));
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
            PdfLayout.AddHeading(section, "Overdue invoices");
            var overdue = PdfLayout.AddTable(section, new TableColumn("Project", 4.8), new TableColumn("Client", 4.6), new TableColumn("Invoice", 3.0),
                new TableColumn("Overdue", 2.2, true), new TableColumn("Amount", 2.8, true));
            foreach (var a in r.Overdue)
            {
                PdfLayout.AddRow(overdue, false, a.ProjectTitle, a.ClientName ?? "-", a.InvoiceNumber ?? "-", $"{a.DaysOverdue ?? 0} days", Whole(a.Amount ?? 0));
            }
        }

        if (r.FollowUps.Count > 0)
        {
            PdfLayout.AddHeading(section, "To follow up");
            foreach (var line in r.FollowUps)
            {
                var paragraph = section.AddParagraph("•  " + line);
                paragraph.Format.SpaceAfter = Unit.FromPoint(4);
                paragraph.Format.LeftIndent = Unit.FromCentimeter(0.4);
                paragraph.Format.FirstLineIndent = Unit.FromCentimeter(-0.4);
            }
        }

        PdfLayout.AddNote(section,
            "How these figures are counted: revenue is cash received, net of TVA, converted to US dollars at each day's rate. Costs are those dated in the year; " +
            "salaries of admins and site staff are company costs, while Design hours are costed to their projects. Amounts with no exchange rate for their day " +
            "are left out of the totals. Nothing is stored: a report made again later may differ.", 14);
    }

    /// <summary>The company's own money: what came in, what went out, and the balance it left month by month.</summary>
    private static void CompanyCash(Section section, AnnualReport r)
    {
        if (r.Book is not { } book)
        {
            return;
        }

        section.AddPageBreak();
        var span = book.Months.Count switch
        {
            0 => "",
            12 => "January to December. ",
            _ => $"January to {book.Months[^1].Month.ToString("MMMM", Invariant)}: a month counts once it has ended. ",
        };
        PdfLayout.AddTitle(section, "Company cash: money in and out",
            span + "The company's own money in US dollars. Execution sites keep their own accounts; only the supervision taken from them comes in.");
        var openingNote = book.OpeningSet ? "Set by hand" : $"{book.Year - 1}'s closing balance";
        if (book.Months.Count == 0)
        {
            PdfLayout.AddFactGrid(section, [new("Opening balance", Whole(book.Opening), openingNote)]);
            PdfLayout.AddNote(section, "January is counted once it has ended.", 6);
            return;
        }

        PdfLayout.AddFactGrid(section,
        [
            new("Opening balance", Whole(book.Opening), openingNote),
            new("Money in", Whole(book.In)),
            new("Money out", Out(book.Out)),
            new(book.Months.Count == 12 ? "Closing balance" : "Balance now", Whole(book.Closing), Signed(book.Closing - book.Opening) + " over the year"),
        ]);
        if (book.OpeningSet && !string.IsNullOrWhiteSpace(book.OpeningReason))
        {
            PdfLayout.AddNote(section, $"Opening balance: {book.OpeningReason}", 4);
        }

        var insights = CompanyCashRules.Insights(book);
        if (insights.Count > 0)
        {
            PdfLayout.AddHeading(section, "What stood out");
            foreach (var line in insights)
            {
                var paragraph = section.AddParagraph("•  " + line);
                paragraph.Format.SpaceAfter = Unit.FromPoint(4);
                paragraph.Format.LeftIndent = Unit.FromCentimeter(0.4);
                paragraph.Format.FirstLineIndent = Unit.FromCentimeter(-0.4);
            }
        }

        var balances = book.Balances;
        if (book.Months.Count > 1)
        {
            PdfLayout.AddHeading(section, "Each month: what was left (bars) and the balance (line)");
            TrendChart(section, book.Months.Select(m => m.Month).ToList(), "Net", book.Months.Select(m => m.Net).ToList(), "Balance", balances);
        }

        PdfLayout.AddHeading(section, "Balance by month");
        var balance = PdfLayout.AddTable(section, new TableColumn("Month", 3.4), new TableColumn("Money in", 3.5, true), new TableColumn("Money out", 3.5, true),
            new TableColumn("Net", 3.5, true), new TableColumn("Balance", 3.5, true));
        PdfLayout.AddRow(balance, false, "Opening", "", "", "", Whole(book.Opening));
        for (var i = 0; i < book.Months.Count; i++)
        {
            var m = book.Months[i];
            PdfLayout.AddRow(balance, false, m.Month.ToString("MMMM", Invariant), Whole(m.In), Out(m.Out), Signed(m.Net), Whole(balances[i]));
        }

        PdfLayout.AddRow(balance, true, "Year", Whole(book.In), Out(book.Out), Signed(book.In - book.Out), Whole(book.Closing));
        KeepTogether(balance);

        PdfLayout.AddHeading(section, "Money in by month");
        var moneyIn = PdfLayout.AddTable(section, new TableColumn("Month", 3.4), new TableColumn("Design clients", 2.8, true), new TableColumn("Supervision", 2.8, true),
            new TableColumn("Advances back", 2.8, true), new TableColumn("Put in", 2.8, true), new TableColumn("Total in", 2.8, true));
        foreach (var m in book.Months)
        {
            PdfLayout.AddRow(moneyIn, false, m.Month.ToString("MMMM", Invariant), Whole(m.DesignPayments), Whole(m.Supervision), Whole(m.AdvancesRepaid), Whole(m.PutIn), Whole(m.In));
        }

        PdfLayout.AddRow(moneyIn, true, "Year", Whole(book.Months.Sum(m => m.DesignPayments)), Whole(book.Months.Sum(m => m.Supervision)),
            Whole(book.Months.Sum(m => m.AdvancesRepaid)), Whole(book.Months.Sum(m => m.PutIn)), Whole(book.In));
        KeepTogether(moneyIn);

        PdfLayout.AddHeading(section, "Money out by month");
        var moneyOut = PdfLayout.AddTable(section, new TableColumn("Month", 2.4), new TableColumn("Salaries", 2.15, true), new TableColumn("Office", 2.15, true),
            new TableColumn("One-offs", 2.15, true), new TableColumn("Advances", 2.15, true), new TableColumn("Project costs", 2.15, true),
            new TableColumn("Taken out", 2.1, true), new TableColumn("Total out", 2.15, true));
        foreach (var m in book.Months)
        {
            PdfLayout.AddRow(moneyOut, false, m.Month.ToString("MMMM", Invariant), Out(m.Salaries), Out(m.Office), Out(m.OneOffs), Out(m.Advances), Out(m.ProjectCosts),
                Out(m.TakenOut), Out(m.Out));
        }

        PdfLayout.AddRow(moneyOut, true, "Year", Out(book.Months.Sum(m => m.Salaries)), Out(book.Months.Sum(m => m.Office)), Out(book.Months.Sum(m => m.OneOffs)),
            Out(book.Months.Sum(m => m.Advances)), Out(book.Months.Sum(m => m.ProjectCosts)), Out(book.Months.Sum(m => m.TakenOut)), Out(book.Out));
        KeepTogether(moneyOut);

        if (book.Categories.Count > 0)
        {
            PdfLayout.AddHeading(section, "Where the money went");
            var where = PdfLayout.AddTable(section, new TableColumn("Spent on", 8.4), new TableColumn("Amount", 4.5, true), new TableColumn("Share of money out", 4.5, true));
            foreach (var c in book.Categories)
            {
                PdfLayout.AddRow(where, false, c.Name, Out(c.Amount), book.Out == 0 ? "-" : MonthlyReportRules.Pct(c.Amount / book.Out, 0));
            }

            PdfLayout.AddRow(where, true, "Money out", Out(book.Out), "100%");
            KeepTogether(where);
        }

        if (book.Adjustments.Count > 0)
        {
            PdfLayout.AddHeading(section, "Money put in or taken out by hand");
            var moved = PdfLayout.AddTable(section, new TableColumn("Day", 2.6), new TableColumn("Amount", 2.8, true), new TableColumn("Why", 8.6), new TableColumn("By", 3.4));
            foreach (var a in book.Adjustments)
            {
                PdfLayout.AddRow(moved, false, PdfLayout.Date(a.Day), Signed(a.Amount), a.Reason, a.By);
            }
        }

        var unconverted = book.Unconverted.Count == 0
            ? ""
            : " Left out for want of an exchange rate: " + string.Join(", ", book.Unconverted.Select(u => $"{u.Total.ToString("N0", Invariant)} {u.Currency}")) + ".";
        PdfLayout.AddNote(section,
            "How the cash is counted: money in is what Design's clients paid (with TVA), the supervision taken from sites, advances paid back in cash and money put in. " +
            "Money out is the salaries handed over (less what came off them for advances), office costs, one-off expenses, advances given, Design's project expenses " +
            "and money taken out. Each year starts with the last one's closing balance unless one is set on Settings › Finance." + unconverted, 14);
    }

    private static decimal Direct(CompanyMonthResponse m) => m.Labour + m.Expenses + m.Materials + m.GroundLabour;

    private static decimal Company(CompanyMonthResponse m) => m.Overhead + m.OneOffExpenses + m.FixedSalaries + m.PaidLeave + m.OvertimePremium + m.AdvanceWriteOffs + m.AiMedia;
}
