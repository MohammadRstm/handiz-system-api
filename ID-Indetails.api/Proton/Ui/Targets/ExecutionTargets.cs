using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Boqs.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>Execution's own: construction sites' BOQs, pocket money, supervision and daily logs.</summary>
public static class ExecutionTargets
{
    public static readonly ProtonTargetArea Area = new(
        "Execution",
        "construction sites",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.Pocket] = new("the pocket money", "pocket money: site profit set aside and paid back; optionally its transactions tab",
                ProtonEndpoint.Of<PocketController>(nameof(PocketController.Get)), OnlyIn: DomainCodes.Execution)
            {
                Tabs = new Dictionary<ProtonPageTab, ProtonEndpoint?> { [ProtonPageTab.Overview] = null, [ProtonPageTab.Transactions] = null },
            },
            [ProtonPage.SiteLogs] = new("the daily logs", "every site staff member's daily logs, newest first; not your own",
                ProtonEndpoint.Of<SiteLogsController>(nameof(SiteLogsController.List)), OnlyIn: DomainCodes.Execution),
            [ProtonPage.DailyLog] = new("your daily log", "a site staff member's own daily logs, to write one; not everyone's",
                ProtonEndpoint.Of<SiteLogsController>(nameof(SiteLogsController.Mine)), OnlyIn: DomainCodes.Execution) { EmployeeOnly = true },
            [ProtonPage.MySites] = new("your sites", "the sites a site staff member oversees, not the company's list",
                ProtonEndpoint.Of<SiteLogsController>(nameof(SiteLogsController.MySites)), OnlyIn: DomainCodes.Execution) { EmployeeOnly = true },
            [ProtonPage.BoqSites] = new("your BOQ sites", "for BOQ authors: the sites they write drafts for, not a site's BOQs part",
                ProtonEndpoint.Of<BoqSitesController>(nameof(BoqSitesController.List)))
            {
                // the app's boqAuthor rule: whoever manages pricing uses each site's own page instead
                Refuses = access => access.Has(PermissionCodes.ProjectPricingManage)
                    ? "Whoever manages pricing reads a site's BOQs on the site's own page: open the site with part boqs."
                    : null,
                About = DomainCodes.Execution,
            },
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            [ProtonSurface.SitePricing] = new("the site's supervision and TVA", "a site's supervision rate and TVA rate, not supervision taken",
                ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdatePricing)), ProtonRefType.Project, DomainCodes.Execution),
            // an Execution client site's BOQs and pocket money: the windows open, the person decides
            [ProtonSurface.ViewBoq] = new("the BOQ", "a client site's BOQ or variation order (VO) in its editor (item_id from list_boqs)",
                ProtonEndpoint.Of<BoqsController>(nameof(BoqsController.Get)), ProtonRefType.Project, DomainCodes.Execution),
            [ProtonSurface.NewBoqDraft] = new("a new BOQ draft", "an engineer's private BOQ draft on a site, not a client BOQ",
                ProtonEndpoint.OfWrite<BoqsController>(nameof(BoqsController.Create)), ProtonRefType.Project, DomainCodes.Execution)
            {
                AlsoNeeds = [PermissionCodes.BoqCreate],
            },
            [ProtonSurface.NewClientBoq] = new("a new client BOQ", "a BOQ for a site's client to agree, not a new client",
                ProtonEndpoint.OfWrite<BoqsController>(nameof(BoqsController.Create)), ProtonRefType.Project, DomainCodes.Execution)
            {
                AlsoNeeds = [PermissionCodes.ProjectPricingManage],
            },
            [ProtonSurface.NewSiteVo] = new("a new site variation order", "a variation order (VO) changing a site's agreed price, not Design's",
                ProtonEndpoint.OfWrite<BoqsController>(nameof(BoqsController.Create)), ProtonRefType.Project, DomainCodes.Execution)
            {
                AlsoNeeds = [PermissionCodes.ProjectPricingManage],
            },
            [ProtonSurface.SendBoq] = new("the send BOQ window", "emails a site's client BOQ or VO to the client (item_id from list_boqs)",
                ProtonEndpoint.OfWrite<BoqsController>(nameof(BoqsController.Email)), ProtonRefType.Project, DomainCodes.Execution, EmailsSomeone: true)
            {
                AlsoNeeds = [PermissionCodes.ProjectPricingManage],
            },
            [ProtonSurface.ToPocket] = new("the move to pocket money form", "move part of a site's profit into the pocket money, optionally its round-off",
                ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Contribute)), ProtonRefType.Project, DomainCodes.Execution)
            {
                Options = new HashSet<ProtonOpenOption> { ProtonOpenOption.RoundOff },
            },
            [ProtonSurface.AskPocket] = new("the ask the pocket money form", "ask the pocket money to pay a site that runs short",
                ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Ask)), ProtonRefType.Project, DomainCodes.Execution),
            [ProtonSurface.SupervisionTaken] = new("the supervision taken form", "records supervision taken from a site (not a cost), not its rate; to read it: part supervision",
                ProtonEndpoint.OfWrite<SupervisionWithdrawalsController>(nameof(SupervisionWithdrawalsController.Create)), ProtonRefType.Project, DomainCodes.Execution)
            {
                AlsoReads = [ProtonEndpoint.Of<SupervisionWithdrawalsController>(nameof(SupervisionWithdrawalsController.List))],
            },
            // a site's records: its expenses sheet, a week of ground labour and who oversees it
            [ProtonSurface.NewSiteExpense] = new("the add expenses sheet", "add expenses to an Execution site (costs only), not a Design project's or the company's",
                ProtonEndpoint.OfWrite<SiteExpensesController>(nameof(SiteExpensesController.Add)), ProtonRefType.Project, DomainCodes.Execution),
            [ProtonSurface.LabourWeek] = new("the labour week", "one week of a site's ground labour (day: any day in it; none: this week)",
                ProtonEndpoint.Of<LabourController>(nameof(LabourController.GetWeek)), ProtonRefType.Project, DomainCodes.Execution) { TakesDay = true },
            [ProtonSurface.SiteStaff] = new("the site's staff", "who oversees one site, not the company's people",
                ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdateStaff)), ProtonRefType.Project, DomainCodes.Execution),
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.Boq] = new("BOQ", "a site's BOQ or variation order (VO), with its lines and PDF",
                ProtonEndpoint.Of<BoqsController>(nameof(BoqsController.Get)), IdsFrom: "list_boqs") { Surface = ProtonSurface.ViewBoq },
        });
}

/// <summary>Reads the Execution business's records for open_record, through their own services. Only a BOQ is one, and it has no name to search.</summary>
public sealed class ExecutionRecordReader(IBoqService boqs) : IProtonRecordReader
{
    public bool Reads(ProtonRefType type) => type == ProtonRefType.Boq;

    /// <summary>A BOQ opens as the BOQ window of its site (view_boq), as the app already shows it.</summary>
    public async Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (type != ProtonRefType.Boq)
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Not an Execution record.");
        }

        var boq = await boqs.GetAsync(id, cancellationToken);
        var name = BoqText.Name(boq);
        var record = new ProtonRef(type, id, name, DomainCodes.Execution, boq.ProjectId);
        return new ProtonOpenable(record, new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, name, boq.ProjectId, DomainCodes.Execution, Surface: ProtonSurface.ViewBoq, ItemId: id));
    }

    public Task<IReadOnlyList<FoundRecord>> SearchAsync(
        ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FoundRecord>>([]);
}

/// <summary>
/// The windows of an Execution site that start or send a BOQ, checked as the BOQs panel offers them: who may start the
/// kind, a site with a client that is still open, a VO only once a client BOQ is agreed, and a BOQ to send that belongs
/// to the site, is a client BOQ or VO, and has lines. Opening sends and makes nothing.
/// </summary>
public sealed class ExecutionSurfaceRules(IProjectService projects, IBoqService boqs) : IProtonSurfaceRules
{
    public bool Checks(ProtonSurface surface) =>
        surface is ProtonSurface.NewBoqDraft or ProtonSurface.NewClientBoq or ProtonSurface.NewSiteVo or ProtonSurface.SendBoq;

    public async Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var site = record?.Id ?? throw new ProtonToolInputException("Which site? Give its id from find.");
        await BoqText.OpenSiteAsync(projects, site, cancellationToken);
        var caller = BoqText.CallerOf(context.Access);
        switch (input.Surface)
        {
            case ProtonSurface.NewBoqDraft:
                BoqText.RequireCreate(BoqKind.Internal, caller);
                return null;
            case ProtonSurface.NewClientBoq:
                BoqText.RequireCreate(BoqKind.Client, caller);
                return null;
            case ProtonSurface.NewSiteVo:
                BoqText.RequireCreate(BoqKind.Vo, caller);
                return BoqText.ClientAgreed(await boqs.ListAsync(site, cancellationToken))
                    ? null
                    : throw new ProtonToolInputException("A variation order can be made once the site's client BOQ is agreed.");
            default:
                BoqText.RequireCreate(BoqKind.Client, caller);
                var id = input.ItemId ?? throw new ProtonToolInputException("Which BOQ? Give its id from list_boqs.");
                var boq = await boqs.GetAsync(id, cancellationToken);
                if (boq.ProjectId != site)
                {
                    throw new NotFoundException("Not found.");
                }

                return boq.Kind == BoqKind.Internal ? throw new ProtonToolInputException("An internal draft isn't sent to the client: only a client BOQ or a VO is.")
                    : boq.LineCount == 0 ? throw new ProtonToolInputException("The BOQ has no lines yet, so it can't be sent.")
                    : id;
        }
    }
}
