using ID_Indetails.api.Business.Finance.Intelligence;
using ID_Indetails.api.Enums;
using Shouldly;
using static ID_Indetails.api.Business.Finance.Intelligence.PipelineRules;

namespace ID_Indetails.UnitTests.Business;

/// <summary>The pipeline: prices sent and waiting, agreed work still to bill and owed, and the leads worth a look.</summary>
public class PipelineRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly Settings Rules = new(DueSoonDays: 30, ChaseQuoteDays: 21, TopItems: 10);

    private static Site SiteOf(long id, bool agreed = false) => new(id, $"Site {id}", "Rawda", 0.10m, 0.11m, agreed);

    private static SentDraft Draft(long id, long projectId, BoqKind kind, decimal work, int daysAgo, decimal permits = 0, int firstDaysAgo = -1)
        => new(id, projectId, kind, $"BQ-2026-{id:000}", $"Draft {id}", work, permits, Today.AddDays(-(firstDaysAgo < 0 ? daysAgo : firstDaysAgo)),
            Today.AddDays(-daysAgo));

    [Fact]
    public void A_sent_client_draft_is_priced_at_the_sites_rates_with_TVA_on_the_work_only()
    {
        var quoted = QuotesOf([Draft(1, 10, BoqKind.Client, 10_000m, 3, permits: 500m)], new Dictionary<long, Site> { [10] = SiteOf(10) }, Today, Rules);

        var quote = quoted.Items.ShouldHaveSingleItem();
        // work 10,000 + supervision 1,000 + permits 500; TVA 11% on the work alone
        quote.Revenue.ShouldBe(11_500m);
        quote.ClientTotal.ShouldBe(12_600m);
        quote.DaysWaiting.ShouldBe(3);
        quote.Chase.ShouldBeFalse();
        quoted.Revenue.ShouldBe(11_500m);
        quoted.ClientTotal.ShouldBe(12_600m);
    }

    [Fact]
    public void A_site_with_none_agreed_counts_only_its_latest_sent_client_draft_since_one_can_be_agreed()
    {
        var quoted = QuotesOf(
            [Draft(1, 10, BoqKind.Client, 10_000m, 30), Draft(2, 10, BoqKind.Client, 12_000m, 5)],
            new Dictionary<long, Site> { [10] = SiteOf(10) }, Today, Rules);

        quoted.Count.ShouldBe(1);
        quoted.Items.ShouldHaveSingleItem().BoqId.ShouldBe(2);
    }

    [Fact]
    public void Once_the_client_BOQ_is_agreed_its_other_drafts_wait_for_nothing_and_each_sent_VO_counts()
    {
        var quoted = QuotesOf(
            [Draft(1, 10, BoqKind.Client, 10_000m, 30), Draft(2, 10, BoqKind.Vo, 1_000m, 25), Draft(3, 10, BoqKind.Vo, 2_000m, 2)],
            new Dictionary<long, Site> { [10] = SiteOf(10, agreed: true) }, Today, Rules);

        quoted.Items.Select(q => q.BoqId).ShouldBe([2, 3]);
        quoted.ToChase.ShouldBe(1);
        // the one waiting longest past the chase days comes first, then by size
        quoted.Items[0].Chase.ShouldBeTrue();
        quoted.Items[0].DaysWaiting.ShouldBe(25);
    }

    [Fact]
    public void A_VO_on_a_site_whose_client_BOQ_isnt_agreed_and_a_draft_of_a_site_not_open_are_left_out()
    {
        var quoted = QuotesOf(
            [Draft(1, 10, BoqKind.Vo, 1_000m, 1), Draft(2, 99, BoqKind.Client, 5_000m, 1)],
            new Dictionary<long, Site> { [10] = SiteOf(10) }, Today, Rules);

        quoted.Count.ShouldBe(0);
        quoted.Items.ShouldBeEmpty();
    }

    [Fact]
    public void Waiting_is_counted_from_the_last_time_it_was_sent_and_the_chase_days_are_the_owners()
    {
        var quoted = QuotesOf([Draft(1, 10, BoqKind.Client, 1_000m, 21, firstDaysAgo: 60)], new Dictionary<long, Site> { [10] = SiteOf(10) }, Today, Rules);

        var quote = quoted.Items.ShouldHaveSingleItem();
        quote.FirstSentOn.ShouldBe(Today.AddDays(-60));
        quote.DaysWaiting.ShouldBe(21);
        quote.Chase.ShouldBeTrue();
        QuotesOf([Draft(1, 10, BoqKind.Client, 1_000m, 21)], new Dictionary<long, Site> { [10] = SiteOf(10) }, Today, Rules with { ChaseQuoteDays = 22 })
            .ToChase.ShouldBe(0);
    }

    [Fact]
    public void The_list_names_the_top_items_and_the_totals_count_them_all()
    {
        var drafts = Enumerable.Range(1, 12).Select(i => Draft(i, i, BoqKind.Client, i * 1_000m, 1)).ToList();
        var sites = Enumerable.Range(1, 12).ToDictionary(i => (long)i, i => SiteOf(i));

        var quoted = QuotesOf(drafts, sites, Today, Rules with { TopItems = 3 });

        quoted.Count.ShouldBe(12);
        quoted.Items.Select(q => q.BoqId).ShouldBe([12, 11, 10]);
        quoted.Revenue.ShouldBe(drafts.Sum(d => d.WorkUsd * 1.10m));
    }

    [Fact]
    public void Agreed_work_adds_up_what_is_left_to_bill_and_owed_with_overdue_and_due_soon_from_the_open_invoices()
    {
        var agreed = AgreedOf(
            [new AgreedProject(1, "Villa", "Rawda", 5_000m, 2_000m, 1_000m), new AgreedProject(2, "Shop", null, 0m, 0m, 0m)],
            [
                new OpenInvoice(Today.AddDays(-10), 1_000m),
                new OpenInvoice(Today, 400m),
                new OpenInvoice(Today.AddDays(30), 600m),
                new OpenInvoice(Today.AddDays(31), 700m),
                new OpenInvoice(null, 300m),
            ],
            Today, Rules);

        agreed.OpenProjects.ShouldBe(2);
        agreed.ToBill.ShouldBe(5_000m);
        agreed.Outstanding.ShouldBe(3_000m);
        agreed.Overdue.ShouldBe(1_000m);
        agreed.OverdueCount.ShouldBe(1);
        // due today and within 30 days; the one in 31 days and the one with no due day are later
        agreed.DueSoon.ShouldBe(1_000m);
        // a project with nothing left to bill isn't named
        agreed.TopToBill.ShouldHaveSingleItem().ProjectId.ShouldBe(1);
    }

    private static Lead LeadOf(long id, LeadStatus status, LeadLabel label = LeadLabel.QualifiedExplicit, int? deadlineIn = null, decimal score = 50)
        => new(id, $"Org {id}", "Lebanon", LeadStage.Tender, label, status, deadlineIn is { } d ? Today.AddDays(d) : null, score, false);

    [Fact]
    public void The_leads_worth_a_look_are_the_shortlisted_and_the_new_qualified_ones_still_open()
    {
        var leads = LeadsOf(
            [
                LeadOf(1, LeadStatus.Shortlisted, LeadLabel.ProspectOnly),
                LeadOf(2, LeadStatus.New),
                LeadOf(3, LeadStatus.New, LeadLabel.QualifiedIndirect, deadlineIn: 10),
                LeadOf(4, LeadStatus.New, LeadLabel.ProspectOnly),
                LeadOf(5, LeadStatus.Dismissed),
                LeadOf(6, LeadStatus.New, LeadLabel.Expired),
                LeadOf(7, LeadStatus.Shortlisted, deadlineIn: -1),
            ],
            Today, Rules);

        leads.Shortlisted.ShouldBe(1);
        leads.NewQualified.ShouldBe(2);
        leads.DeadlineSoon.ShouldBe(1);
        leads.Top.Select(l => l.Id).ShouldBe([1, 3, 2]);
    }

    [Fact]
    public void Shortlisted_leads_come_first_then_the_soonest_deadline_then_the_best_score()
    {
        var leads = LeadsOf(
            [
                LeadOf(1, LeadStatus.New, score: 90),
                LeadOf(2, LeadStatus.New, deadlineIn: 40, score: 10),
                LeadOf(3, LeadStatus.Shortlisted, score: 5),
                LeadOf(4, LeadStatus.New, deadlineIn: 5, score: 20),
            ],
            Today, Rules with { TopItems = 3 });

        leads.Top.Select(l => l.Id).ShouldBe([3, 4, 2]);
    }

    [Theory]
    [InlineData(LeadLabel.QualifiedExplicit, true)]
    [InlineData(LeadLabel.QualifiedIndirect, true)]
    [InlineData(LeadLabel.ProspectOnly, false)]
    [InlineData(LeadLabel.Irrelevant, false)]
    public void Only_the_two_qualified_labels_qualify(LeadLabel label, bool qualified) => IsQualified(label).ShouldBe(qualified);
}
