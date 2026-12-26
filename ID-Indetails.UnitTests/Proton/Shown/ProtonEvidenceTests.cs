using System.Text.Json;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Shown;

/// <summary>
/// The page behind an answer (26 December 2026): the model picks from the places its lookups gave it, and code decides
/// which of them may stand as the page the app opens unasked.
/// </summary>
public class ProtonEvidenceTests
{
    private static ProtonEvidencePlace Place(ProtonUiCommandType type, string label, ProtonShownFit fit = ProtonShownFit.Exact, ProtonSurface? surface = null)
        => new(new ProtonUiCommand(type, label, Surface: surface), fit, fit == ProtonShownFit.Exact ? null : "it opens without this filter");

    private static readonly ProtonEvidencePlace Financials = Place(ProtonUiCommandType.OpenPage, "Design's financials");
    private static readonly ProtonEvidencePlace People = Place(ProtonUiCommandType.OpenPage, "Design's people", ProtonShownFit.Near);
    private static readonly ProtonEvidencePlace Villa = Place(ProtonUiCommandType.OpenProject, "Villa Mounir");
    private static readonly ProtonEvidencePlace Reports = Place(ProtonUiCommandType.OpenPage, "Design's reports", ProtonShownFit.Sources);

    [Fact]
    public void A_page_with_the_figures_is_the_main_one_and_the_rest_are_links()
    {
        var evidence = ProtonEvidenceRules.Of(Financials, [Villa, People])!;

        evidence.Main.ShouldBe(Financials);
        evidence.Links.ShouldBe([Villa, People]);
        ProtonEvidenceRules.Of(People, [])!.Main.ShouldBe(People, "nearly the same figures are worth opening, said how they differ");
    }

    /// <summary>The conclusion is on no page, so opening one would look like it showed it.</summary>
    [Fact]
    public void A_page_with_only_what_it_was_worked_out_from_is_offered()
    {
        var evidence = ProtonEvidenceRules.Of(Reports, [Villa])!;

        evidence.Main.ShouldBeNull();
        evidence.Links.ShouldBe([Reports, Villa]);
    }

    [Theory]
    [InlineData(ProtonSurface.ViewInvoice, false)]
    [InlineData(ProtonSurface.ProjectProgress, false)]
    [InlineData(ProtonSurface.MessagePerson, false)]
    [InlineData(ProtonSurface.CompanyOverviewTab, true)]
    [InlineData(ProtonSurface.SettingsSection, true)]
    public void A_window_never_opens_unasked_a_tab_may(ProtonSurface surface, bool opens)
        => (ProtonEvidenceRules.Of(Place(ProtonUiCommandType.OpenSurface, "It", surface: surface), [])!.Main is not null).ShouldBe(opens);

    [Fact]
    public void A_record_that_opens_in_a_window_is_offered()
        => ProtonEvidenceRules.Of(Place(ProtonUiCommandType.OpenRecord, "The post"), [])!.Main.ShouldBeNull();

    [Fact]
    public void Each_place_is_given_once_and_no_more_than_three_links()
    {
        var evidence = ProtonEvidenceRules.Of(Financials, [Financials, Villa, Villa, People, Reports, Place(ProtonUiCommandType.OpenClient, "Acme")])!;

        evidence.Links.ShouldBe([Villa, People, Reports]);
    }

    [Fact]
    public void Nothing_opened_is_no_evidence()
    {
        ProtonEvidenceRules.Of(null, []).ShouldBeNull();
        ProtonEvidenceRules.Of(null, [Villa])!.Links.ShouldBe([Villa]);
    }

    [Fact]
    public void Someone_who_is_not_to_be_moved_is_offered_every_place()
    {
        var offered = ProtonEvidenceRules.OnlyOffered(new ProtonEvidence(Financials, [Villa]));

        offered.Main.ShouldBeNull();
        offered.Links.ShouldBe([Financials, Villa]);
        ProtonEvidenceRules.OnlyOffered(new ProtonEvidence(null, [Villa])).Links.ShouldBe([Villa]);
    }

    private static ProtonToolContext Context() => ProtonTestPeople.Context(ProtonTestPeople.All["super admin"]);

    private static ProtonShownNote NoteOf(string tool, ProtonToolContext context)
        => ProtonShownNote.Of(Shown.Of(ShownCases.All.First(c => c.Tool == tool), context), ProtonReach.Everything, context);

    private static object? Opens(ProtonResultPlace place) => place switch
    {
        ProtonResultPlace.Record record => record.Open,
        ProtonResultPlace.Page page => page.Open,
        ProtonResultPlace.Surface surface => surface.Open,
        _ => null,
    };

    [Fact]
    public void Every_place_a_lookup_gives_can_be_named_and_opened_as_it_was_given()
    {
        var context = Context();
        foreach (var example in ShownCases.All)
        {
            var given = ProtonShownNote.Of(Shown.Of(example, context), ProtonReach.Everything, context);
            var note = context.HoldPlace(given);

            (note.Place is null).ShouldBe(given.Fit == ProtonShownFit.Nowhere, example.ToString());
            if (note.Place is { } id)
            {
                var held = context.Place(id).ShouldNotBeNull();
                (held.Fit, held.Why).ShouldBe((given.Fit, given.Why));
                Opens(held.Place).ShouldBe((object?)given.OpenRecord ?? (object?)given.OpenPage ?? given.OpenSurface);
            }
        }

        context.NewPlaces.Select(p => p.Id).ShouldBeUnique();
    }

    [Fact]
    public void The_model_reads_a_places_id_beside_its_fit()
    {
        var context = Context();
        var note = JsonSerializer.SerializeToElement(context.HoldPlace(NoteOf("get_domain_finance", context)), ProtonJson.Options);

        note.GetProperty("place").GetString().ShouldBe("s1");
        note.GetProperty("fit").GetString().ShouldBe("exact");
        note.TryGetProperty("open_page", out _).ShouldBeTrue();
        note.EnumerateObject().Select(p => p.Name).ShouldNotContain("where");
    }

    [Fact]
    public void A_chat_keeps_its_last_places_and_never_gives_an_id_twice()
    {
        var conversation = new ProtonConversation(Guid.NewGuid(), 1, "access");
        for (var question = 0; question < 3; question++)
        {
            var context = Context();
            context.HoldPlaces(conversation.Places, conversation.NextPlace);
            for (var lookup = 0; lookup < 20; lookup++)
            {
                context.HoldPlace(NoteOf("get_domain_finance", context));
            }

            conversation.KeepPlaces(context.NewPlaces, context.NextPlace);
        }

        conversation.Places.Count.ShouldBe(ProtonConversation.MaxPlaces);
        conversation.Places.Select(p => p.Id).ShouldBeUnique();
        conversation.Places[^1].Id.ShouldBe("s60");
        conversation.Places[0].Id.ShouldBe("s21");
    }

    [Fact]
    public void A_place_the_model_was_never_given_is_forgotten()
    {
        var context = Context();
        var note = context.HoldPlace(NoteOf("get_domain_finance", context));

        context.DropPlace(note.Place!);

        context.Place(note.Place!).ShouldBeNull();
        context.NewPlaces.ShouldBeEmpty();
        context.HoldPlace(NoteOf("get_domain_finance", context)).Place.ShouldBe("s2");
    }

    private static Task<ProtonToolOutput> AskAsync(ProtonToolContext context, object input)
        => new ShowEvidenceTool().RunAsync(JsonSerializer.SerializeToElement(input), context, CancellationToken.None);

    [Fact]
    public async Task The_model_picks_from_the_places_its_lookups_gave_it()
    {
        var context = Context();
        context.HoldPlace(NoteOf("get_domain_finance", context));
        context.HoldPlace(NoteOf("get_project_financials", context));

        var asked = (await AskAsync(context, new { main = "s2", links = new[] { "s1" } })).Evidence.ShouldNotBeNull();

        asked.Main!.Place.ShouldBeOfType<ProtonResultPlace.Record>();
        asked.Links.ShouldHaveSingleItem().Id.ShouldBe("s1");
    }

    [Fact]
    public async Task A_place_no_lookup_gave_is_refused()
    {
        var context = Context();
        context.HoldPlace(NoteOf("get_domain_finance", context));

        foreach (var input in new object[]
                 {
                     new { main = "s9" }, new { main = "financials" }, new { main = "s1", links = new[] { "s2" } }, new { }, new { links = Array.Empty<string>() },
                     new { main = "s1", links = new[] { "s1", "s1", "s1", "s1" } },
                 })
        {
            await Should.ThrowAsync<ProtonToolInputException>(() => AskAsync(context, input));
        }
    }
}
