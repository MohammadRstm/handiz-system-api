using System.ComponentModel;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="Before">Who oversaw the site when proposed: if that changed since, the card's list no longer holds.</param>
public sealed record SiteStaffArgs(long ProjectId, string Title, UpdateProjectStaffRequest Request, IReadOnlyList<long> Before);

public sealed record SiteStaffInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("Execution employees to put on the site (ids from find): active Execution employees.")]
    public IReadOnlyList<long>? Add { get; init; }

    [Description("People on the site's staff to take off. A site may be left with no staff.")]
    public IReadOnlyList<long>? Remove { get; init; }
}

/// <summary>
/// Changes who oversees an Execution site, once confirmed (PUT /api/projects/{id}/staff): people put on and taken off,
/// by name on the card. Each one on it is an active Execution employee; a site may have none. The endpoint takes the
/// whole list, so the tool sends the staff as they are with the change made.
/// </summary>
public sealed class ProposeSiteStaffTool(IProjectService projects, IEmployeeService employees)
    : ProtonActionTool<SiteStaffInput, SiteStaffArgs>
{
    public override string Name => "propose_site_staff";

    public override string Description =>
        "Propose changing who oversees an Execution site: people to add (each an active Execution employee) and people " +
        "to take off. A site may be left with no staff. Taken off, their past daily logs and records stay theirs.";

    // the site's staff part
    protected override ProtonResultPlace PlaceOf(SiteStaffArgs args, ProtonActionDone done)
        => ProtonResultPlace.Of(done.Refs[0], ProtonProjectSection.Financials, ProtonProjectPart.Staff);

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdateStaff));

    protected override async Task<(SiteStaffArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SiteStaffInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var site = await projects.GetAsync(input.ProjectId, cancellationToken);
        if (site.Domain != DomainCodes.Execution)
        {
            throw new ProtonToolInputException("Only an Execution site has staff overseeing it.");
        }

        var current = site.Staff ?? [];
        var add = (input.Add ?? []).Distinct().ToList();
        var remove = (input.Remove ?? []).Distinct().ToList();
        if (add.Count == 0 && remove.Count == 0)
        {
            throw new ProtonToolInputException("Name someone to add or to take off.");
        }

        if (add.Intersect(remove).Any())
        {
            throw new ProtonToolInputException("Someone can't be both added and taken off.");
        }

        if (current.FirstOrDefault(s => add.Contains(s.Id)) is { } already)
        {
            throw new ProtonToolInputException($"{already.Name} already oversees {site.Title}.");
        }

        if (remove.FirstOrDefault(id => current.All(s => s.Id != id)) is var missing && missing != 0)
        {
            throw new ProtonToolInputException($"Person {missing} isn't on {site.Title}'s staff: get_project lists who is.");
        }

        var after = current.Select(s => s.Id).Where(id => !remove.Contains(id)).Concat(add).ToList();
        // the endpoint checks the whole list, so everyone staying is held to the same rule as those put on
        var candidates = new List<SiteTeamRules.Candidate>();
        foreach (var id in after)
        {
            var person = await employees.GetAsync(id, cancellationToken);
            candidates.Add(new SiteTeamRules.Candidate(person.Id, $"{person.FirstName} {person.LastName}".Trim(), person.Role, person.Domain, person.Status));
        }

        SiteTeamRules.CheckStaff(after, candidates).ThrowIfDenied();
        string Names(IEnumerable<string> names) => string.Join(", ", names) is { Length: > 0 } list ? list : "none";
        var changes = new List<ProtonChange>();
        if (add.Count > 0)
        {
            changes.Add(new ProtonChange("Put on", null, Names(candidates.Where(c => add.Contains(c.Id)).Select(c => c.Name))));
        }

        if (remove.Count > 0)
        {
            changes.Add(new ProtonChange("Taken off", null, Names(current.Where(s => remove.Contains(s.Id)).Select(s => s.Name))));
        }

        changes.Add(new ProtonChange("Site staff", Names(current.Select(s => s.Name)), Names(candidates.Select(c => c.Name))));
        return (new SiteStaffArgs(site.Id, site.Title, new UpdateProjectStaffRequest { StaffIds = after }, current.Select(s => s.Id).ToList()),
            new ProtonPreview($"Change who oversees {site.Title}", changes,
                remove.Count > 0 ? "Those taken off keep their past daily logs and records." : null),
            ProjectText.Ref(site));
    }

    protected override object? RequestOf(SiteStaffArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(SiteStaffArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var site = await projects.GetAsync(args.ProjectId, cancellationToken);
        if (!(site.Staff ?? []).Select(s => s.Id).ToHashSet().SetEquals(args.Before))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The site's staff changed since Proton proposed this. Ask again.");
        }

        var saved = await projects.UpdateStaffAsync(args.ProjectId, args.Request, cancellationToken);
        return new ProtonActionDone($"Changed who oversees {args.Title}.", "project", saved.Id, [ProjectText.Ref(saved)]);
    }
}
