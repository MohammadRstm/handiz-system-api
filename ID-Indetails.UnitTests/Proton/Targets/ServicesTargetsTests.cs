using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Targets;

/// <summary>The Website, Talent and Lead Search catalogs and what their readers and window rules cover (16 December 2026).</summary>
public class ServicesTargetsTests
{
    [Fact]
    public void The_website_reader_reads_exactly_the_content_kinds()
    {
        var reader = new WebsiteRecordReader(null!);
        Kinds(reader).ShouldBe([ProtonRefType.WebsiteService, ProtonRefType.WebsiteLocation, ProtonRefType.WebsiteSocialLink], ignoreOrder: true);
        reader.Reads(ProtonRefType.WebsiteProject).ShouldBeFalse();
    }

    [Fact]
    public void The_talent_reader_reads_the_job_and_the_application()
    {
        Kinds(new TalentRecordReader(null!, null!)).ShouldBe([ProtonRefType.TalentJob, ProtonRefType.TalentApplication], ignoreOrder: true);
        TalentTargets.Area.Surfaces[ProtonSurface.TalentCv].Record.ShouldBe(ProtonRefType.TalentApplication);
    }

    [Fact]
    public void An_application_is_named_by_its_applicant_and_job_and_found_by_name_without_repeats()
    {
        TalentRecordReader.ApplicationName("Sara Khoury", "Site architect").ShouldBe("Sara Khoury, Site architect");
        TalentRecordReader.ApplicationName("Sara Khoury", null).ShouldBe("Sara Khoury, general");

        var sara = Application(1, "Sara Khoury", "Site architect");
        var found = TalentRecordReader.MatchByName([sara, sara, Application(2, "Omar Haddad", null), Application(3, "sara Nassar", null)], " sara ", 5);
        found.Select(f => (f.Id, f.Name)).ShouldBe([(1L, "Sara Khoury, Site architect"), (3L, "sara Nassar, general")]);
        TalentRecordReader.MatchByName([sara, Application(3, "Sara Nassar", null)], "sara", 1).Count.ShouldBe(1);
    }

    private static ID_Indetails.api.DTO.Response.Talent.JobApplicationResponse Application(long id, string name, string? job) =>
        new(id, id, name, "x@example.com", null, null, null, null, job, ID_Indetails.api.Enums.JobApplicationStatus.New, null, "cv.pdf", "application/pdf", 1,
            null, null, null, null, null, null, null, false, false, DateTime.UtcNow, null, null, null, []);

    [Fact]
    public void The_lead_search_reader_reads_the_lead_the_run_and_the_objective()
    {
        Kinds(new LeadSearchRecordReader(null!, null!, null!, null!)).ShouldBe(
            [ProtonRefType.LeadSearchLead, ProtonRefType.LeadSearchRun, ProtonRefType.LeadSearchObjective, ProtonRefType.Opportunity], ignoreOrder: true);
    }

    [Fact]
    public void Each_kind_names_its_own_area()
    {
        WebsiteTargets.Area.Records.Values.ShouldAllBe(k => k.Area == DomainCodes.Website);
        TalentTargets.Area.Records.Values.ShouldAllBe(k => k.Area == DomainCodes.Talent);
        LeadSearchTargets.Area.Records.Values.ShouldAllBe(k => k.Area == DomainCodes.Leads);
    }

    [Fact]
    public void No_window_in_these_areas_opens_on_an_item_so_none_has_rules_to_check()
    {
        foreach (var rules in new IProtonSurfaceRules[] { new WebsiteSurfaceRules(), new TalentSurfaceRules(), new LeadSearchSurfaceRules() })
        {
            Enum.GetValues<ProtonSurface>().ShouldNotContain(surface => rules.Checks(surface));
        }
    }

    [Fact]
    public void The_windows_that_email_someone_are_marked_and_the_money_ones_only_show()
    {
        WebsiteTargets.Area.Surfaces[ProtonSurface.InviteWebsiteStaff].EmailsSomeone.ShouldBeTrue();
        TalentTargets.Area.Surfaces[ProtonSurface.InviteTalentStaff].EmailsSomeone.ShouldBeTrue();
        LeadSearchTargets.Area.Surfaces[ProtonSurface.StartLeadSearch].EmailsSomeone.ShouldBeFalse();
        LeadSearchTargets.Area.Surfaces[ProtonSurface.LeadDeeperLook].Record.ShouldBe(ProtonRefType.LeadSearchLead);
        TalentTargets.Area.Surfaces[ProtonSurface.EditTalentJob].Record.ShouldBe(ProtonRefType.TalentJob);
    }

    private static IEnumerable<ProtonRefType> Kinds(IProtonRecordReader reader) =>
        Enum.GetValues<ProtonRefType>().Where(reader.Reads);
}
