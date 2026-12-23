using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Targets;

public class ExecutionTargetsTests
{
    [Fact]
    public void The_record_reader_reads_a_BOQ_and_nothing_else()
    {
        var reader = new ExecutionRecordReader(null!);
        Enum.GetValues<ProtonRefType>().Where(reader.Reads).ShouldBe([ProtonRefType.Boq]);
        ExecutionTargets.Area.Records.Keys.ShouldBe([ProtonRefType.Boq]);
    }

    [Fact]
    public void A_BOQ_opens_as_the_BOQ_window_and_has_no_name_to_search()
    {
        ExecutionTargets.Area.Records[ProtonRefType.Boq].Surface.ShouldBe(ProtonSurface.ViewBoq);
        ExecutionTargets.Area.Records[ProtonRefType.Boq].Search.ShouldBeNull();
    }

    [Fact]
    public void The_rules_check_the_windows_that_start_or_send_a_BOQ_and_no_others()
    {
        var rules = new ExecutionSurfaceRules(null!, null!);
        Enum.GetValues<ProtonSurface>().Where(rules.Checks).ShouldBe(
            [ProtonSurface.NewSiteVo, ProtonSurface.SendBoq, ProtonSurface.NewBoqDraft, ProtonSurface.NewClientBoq], ignoreOrder: true);
    }

    [Fact]
    public void Every_window_is_Executions_and_only_the_send_window_emails_someone()
    {
        foreach (var (surface, spec) in ExecutionTargets.Area.Surfaces)
        {
            spec.OnlyIn.ShouldBe("execution", surface.ToString());
            spec.EmailsSomeone.ShouldBe(surface == ProtonSurface.SendBoq, surface.ToString());
        }
    }

    [Fact]
    public void The_labour_week_takes_a_day_and_the_pocket_form_the_round_off()
    {
        ExecutionTargets.Area.Surfaces[ProtonSurface.LabourWeek].TakesDay.ShouldBeTrue();
        ExecutionTargets.Area.Surfaces[ProtonSurface.ToPocket].Options.ShouldContain(ProtonOpenOption.RoundOff);
    }

    [Fact]
    public void The_BOQ_authors_page_is_in_the_catalog_and_is_not_for_whoever_manages_pricing()
    {
        ExecutionTargets.Area.Pages.ContainsKey(ProtonPage.BoqSites).ShouldBeTrue();
        ExecutionTargets.Area.Pages[ProtonPage.BoqSites].Refuses.ShouldNotBeNull();
    }

    [Fact]
    public void Every_gloss_is_short()
    {
        foreach (var words in ExecutionTargets.Area.Pages.Values.Select(p => p.Words)
                     .Concat(ExecutionTargets.Area.Surfaces.Values.Select(s => s.Words))
                     .Concat(ExecutionTargets.Area.Records.Values.Select(r => r.Words)))
        {
            words.Split(' ').Length.ShouldBeLessThanOrEqualTo(18, words);
        }
    }
}
