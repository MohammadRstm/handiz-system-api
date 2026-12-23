using ID_Indetails.api.DTO.Request.Website;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// The Website service: each change opens the Website page that shows it (a service area, so open_page and never
/// open_record, which needs an endpoint website admins may not hold).
/// </summary>
public sealed class WebsiteResultPlaceCases : IResultPlaceCases
{
    private static readonly ProtonActionDone Nothing = Done("website", 0);

    private static readonly WebsitePictureSource Picture = new(5, "front.jpg");

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_website_project", new WebsiteProjectArgs(ProtonWebsiteStep.Add, null, null, null),
            Done("website_project", 4), ProtonResultPlace.OnPage(ProtonPage.WebsiteProjects), "add"),
        new("propose_website_project", new WebsiteProjectArgs(ProtonWebsiteStep.Update, 4, null, null),
            Done("website_project", 4), ProtonResultPlace.OnPage(ProtonPage.WebsiteProjects), "update"),
        new("propose_website_project", new WebsiteProjectArgs(ProtonWebsiteStep.Delete, 4, null, null),
            Done("website_project", 4), ProtonResultPlace.OnPage(ProtonPage.WebsiteProjects), "delete"),
        new("propose_website_under_construction", new WebsiteUnderConstructionRequest { UnderConstruction = true },
            Nothing, ProtonResultPlace.OnPage(ProtonPage.WebsiteSite)),
        new("propose_website_service", new WebsiteServiceArgs(ProtonWebsiteStep.Add, null, null, null),
            Done("website_service", 0), ProtonResultPlace.OnPage(ProtonPage.WebsiteServices), "add"),
        new("propose_website_service", new WebsiteServiceArgs(ProtonWebsiteStep.Delete, 3, null, null),
            Done("website_service", 3), ProtonResultPlace.OnPage(ProtonPage.WebsiteServices), "delete"),
        new("propose_website_location", new WebsiteLocationArgs(ProtonWebsiteStep.Update, 2, null, null),
            Done("website_location", 2), ProtonResultPlace.OnPage(ProtonPage.WebsiteLocations)),
        new("propose_website_from_design", new WebsiteFromDesignArgs(7, new WebsiteProjectRequest { Title = "Villa", Type = "villa" }, Picture, Picture, []),
            Done("website_project", 4), ProtonResultPlace.OnPage(ProtonPage.WebsiteProjects)),
        new("propose_website_order", new WebsiteOrderArgs(ProtonWebsiteList.Services, new WebsiteOrderRequest { Ids = [1, 2] }, [2, 1]),
            Nothing, ProtonResultPlace.OnPage(ProtonPage.WebsiteServices), "services"),
        new("propose_website_order", new WebsiteOrderArgs(ProtonWebsiteList.Offices, new WebsiteOrderRequest { Ids = [1, 2] }, [2, 1]),
            Nothing, ProtonResultPlace.OnPage(ProtonPage.WebsiteLocations), "offices"),
        new("propose_website_order", new WebsiteOrderArgs(ProtonWebsiteList.Links, new WebsiteOrderRequest { Ids = [1, 2] }, [2, 1]),
            Nothing, ProtonResultPlace.OnPage(ProtonPage.WebsiteContact), "links"),
        new("propose_website_social_link", new WebsiteSocialLinkArgs(ProtonWebsiteStep.Add, null, null, null),
            Done("website_social_link", 0), ProtonResultPlace.OnPage(ProtonPage.WebsiteContact)),
        new("propose_remove_website_favicon", new WebsiteFaviconArgs(11),
            Nothing, ProtonResultPlace.OnPage(ProtonPage.WebsiteSite)),
        new("propose_website_favicon", new WebsiteFaviconSetArgs(7, Picture, null),
            Nothing, ProtonResultPlace.OnPage(ProtonPage.WebsiteSite)),
        new("propose_website_conveyor", new WebsiteConveyorArgs(new WebsiteConveyorRequest { ProjectIds = [4] }, []),
            Nothing, ProtonResultPlace.OnPage(ProtonPage.WebsiteProjects)),
        new("propose_website_picture", new WebsitePictureArgs(ProtonPictureStep.Remove, 4, 9, null, null, DateTime.UnixEpoch),
            Done("website_project", 4), ProtonResultPlace.OnPage(ProtonPage.WebsiteProjects)),
    ];
}
