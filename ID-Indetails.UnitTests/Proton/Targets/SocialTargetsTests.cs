using System.Security.Claims;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.AspNetCore.Authorization;
using Moq;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Targets;

/// <summary>The Social media area's catalog: what it names, how it is read, and which windows have rules of their own.</summary>
public class SocialTargetsTests
{
    private static readonly ProtonSurface[] Surfaces =
    [
        ProtonSurface.NewSocialPost, ProtonSurface.NewSocialCampaign, ProtonSurface.EditSocialCampaign, ProtonSurface.PlanSocialPosts,
        ProtonSurface.BoostSocialPost, ProtonSurface.SocialAdCaps, ProtonSurface.SocialTaggedLinks, ProtonSurface.SocialConsentLetter,
        ProtonSurface.BringWebsitePictures, ProtonSurface.AddProjectPictures, ProtonSurface.MakeSocialMedia, ProtonSurface.InviteSocialStaff,
    ];

    private static readonly ProtonRefType[] Records =
    [
        ProtonRefType.SocialPost, ProtonRefType.SocialCampaign, ProtonRefType.SocialAd,
        ProtonRefType.SocialLead, ProtonRefType.SocialEnquiry, ProtonRefType.SocialLibraryItem,
    ];

    private static SocialRecordReader Reader() => new(
        Mock.Of<ISocialPostService>(), Mock.Of<ISocialCampaignService>(), Mock.Of<ISocialAdsService>(),
        Mock.Of<ISocialLeadsService>(), Mock.Of<ISocialEnquiriesService>(), Mock.Of<ISocialAssetService>());

    private static ProtonToolContext ContextOf(params string[] visibleDomains) => new(
        new ClaimsPrincipal(), new UserAccess(1, RoleCodes.Admin, DomainCodes.Social, [], false, visibleDomains),
        Mock.Of<IAuthorizationService>(), Mock.Of<IServiceProvider>(), new DateOnly(2026, 12, 16), DayOfWeek.Monday);

    [Fact]
    public void The_area_names_its_windows_and_its_records()
    {
        SocialTargets.Area.Surfaces.Keys.ShouldBe(Surfaces, ignoreOrder: true);
        SocialTargets.Area.Records.Keys.ShouldBe(Records, ignoreOrder: true);
    }

    [Fact]
    public void The_reader_reads_exactly_the_areas_records()
    {
        var reader = Reader();
        foreach (var type in Enum.GetValues<ProtonRefType>())
        {
            reader.Reads(type).ShouldBe(Records.Contains(type), type.ToString());
        }
    }

    [Fact]
    public void Every_record_is_in_the_area_and_found_by_name_through_a_list()
    {
        foreach (var (type, kind) in SocialTargets.Area.Records)
        {
            kind.Area.ShouldBe(DomainCodes.Social, type.ToString());
            kind.Search.ShouldNotBeNull(type.ToString());
        }
    }

    [Fact]
    public void Every_window_lives_in_the_area_and_only_the_invitation_emails_someone()
    {
        foreach (var (surface, spec) in SocialTargets.Area.Surfaces)
        {
            spec.OnlyIn.ShouldBe(DomainCodes.Social, surface.ToString());
            spec.EmailsSomeone.ShouldBe(surface == ProtonSurface.InviteSocialStaff, surface.ToString());
        }
    }

    [Fact]
    public void The_windows_that_are_for_one_record_say_which()
    {
        SocialTargets.Area.Surfaces[ProtonSurface.EditSocialCampaign].Record.ShouldBe(ProtonRefType.SocialCampaign);
        SocialTargets.Area.Surfaces[ProtonSurface.BoostSocialPost].Record.ShouldBe(ProtonRefType.SocialPost);
        SocialTargets.Area.Surfaces[ProtonSurface.MakeSocialMedia].Record.ShouldBe(ProtonRefType.SocialLibraryItem);
        // a campaign's links to the website, or the bio's when none is named
        var links = SocialTargets.Area.Surfaces[ProtonSurface.SocialTaggedLinks];
        links.Record.ShouldBe(ProtonRefType.SocialCampaign);
        links.RecordOptional.ShouldBeTrue();
    }

    [Fact]
    public void The_glosses_stay_short()
    {
        var glosses = SocialTargets.Area.Pages.Values.Select(p => p.Words)
            .Concat(SocialTargets.Area.Surfaces.Values.Select(s => s.Words))
            .Concat(SocialTargets.Area.Records.Values.Select(r => r.Words));
        foreach (var words in glosses)
        {
            words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBeLessThanOrEqualTo(14, words);
        }
    }

    [Fact]
    public void The_rules_check_the_windows_that_open_on_a_post_a_picture_or_Design()
    {
        var rules = new SocialSurfaceRules(Mock.Of<ISocialPostService>(), Mock.Of<ISocialAssetService>());
        foreach (var surface in Enum.GetValues<ProtonSurface>())
        {
            rules.Checks(surface).ShouldBe(
                surface is ProtonSurface.BoostSocialPost or ProtonSurface.MakeSocialMedia or ProtonSurface.AddProjectPictures, surface.ToString());
        }
    }

    [Fact]
    public async Task Project_pictures_open_only_for_those_who_see_Design()
    {
        var rules = new SocialSurfaceRules(Mock.Of<ISocialPostService>(), Mock.Of<ISocialAssetService>());
        var input = new OpenSurfaceInput { Surface = ProtonSurface.AddProjectPictures };

        (await rules.ItemAsync(input, null, ContextOf(DomainCodes.Social, DomainCodes.Design), CancellationToken.None)).ShouldBeNull();
        await Should.ThrowAsync<ProtonToolInputException>(() => rules.ItemAsync(input, null, ContextOf(DomainCodes.Social), CancellationToken.None));
    }
}
