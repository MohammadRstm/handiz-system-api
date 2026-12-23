using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Repositories.Projects.Abstraction;
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>The status changes Proton may propose. Completing, archiving and reopening lock or unlock revenue, so they stay in the app.</summary>
public enum ProtonStatusChange
{
    Hold,
    Resume,
}

/// <param name="KeepPaidAhead">Completing only: what the client paid beyond the price becomes part of it.</param>
/// <param name="SettleOwed">Completing only: what becomes of everything the client still owes.</param>
/// <param name="Balance">The owed or paid-ahead amount the card showed, when it settles one: a balance that moved since is refused.</param>
public sealed record ProjectStatusArgs(
    long ProjectId, ProjectStatusRules.Action Action, bool KeepPaidAhead = false, OwedSettlement? SettleOwed = null, decimal? Balance = null);

public sealed record ChangeProjectStatusInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("hold puts an active project on hold; resume makes a held project active again.")]
    public required ProtonStatusChange Change { get; init; }
}

/// <summary>Puts a project on hold or resumes it, through POST /api/projects/{id}/hold or /resume once confirmed.</summary>
public sealed class ProposeChangeProjectStatusTool(IProjectService projects, IProjectStatusService statuses)
    : ProtonActionTool<ChangeProjectStatusInput, ProjectStatusArgs>
{
    public override string Name => "propose_change_project_status";

    public override string Description =>
        "Propose putting a project on hold or resuming it (completing, archiving and reopening are propose_project_lifecycle). " +
        "Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // Hold and Resume share their policies.
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Hold));

    protected override async Task<(ProjectStatusArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ChangeProjectStatusInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        var action = input.Change == ProtonStatusChange.Hold ? ProjectStatusRules.Action.Hold : ProjectStatusRules.Action.Resume;
        var (transition, denial) = ProjectStatusRules.Plan(project.Status, action);
        denial.ThrowIfDenied();

        return (new ProjectStatusArgs(project.Id, action),
            new ProtonPreview(
                action == ProjectStatusRules.Action.Hold ? $"Put {project.Title} on hold" : $"Resume {project.Title}",
                [new ProtonChange("Status", ProjectText.Status(project.Status), ProjectText.Status(transition!.To))],
                "The project's domain is notified, as when the change is made in the app."),
            ProjectText.Ref(project));
    }

    protected override object? RequestOf(ProjectStatusArgs args) => null;

    protected override ChangeProjectStatusInput? UndoOf(ProjectStatusArgs args) => args.Action switch
    {
        ProjectStatusRules.Action.Hold => new() { ProjectId = args.ProjectId, Change = ProtonStatusChange.Resume },
        ProjectStatusRules.Action.Resume => new() { ProjectId = args.ProjectId, Change = ProtonStatusChange.Hold },
        _ => null,
    };

    protected override async Task<ProtonActionDone> ExecuteAsync(ProjectStatusArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await statuses.ChangeAsync(args.ProjectId, args.Action, cancellationToken);
        return new ProtonActionDone($"{project.Title} is now {ProjectText.Status(project.Status).ToLowerInvariant()}.",
            "project", project.Id, [ProjectText.Ref(project)]);
    }

    // the project's own page, where its status shows
    protected override ProtonResultPlace PlaceOf(ProjectStatusArgs args, ProtonActionDone done) => ProtonResultPlace.Of(done.Refs[0]);
}

/// <param name="WasPct">The progress when proposed: if it moved since, the card no longer says what changes.</param>
public sealed record ProjectProgressArgs(long ProjectId, int WasPct, bool WasByHand, SetProjectProgressRequest Request);

public sealed record ProjectProgressInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("The progress to set by hand, a whole percentage from 0 to 100, exactly as the user said it. Leave out with automatic.")]
    public int? ProgressPct { get; init; }

    [Description("True to put the progress back to following the project's requirements.")]
    public bool Automatic { get; init; }
}

/// <summary>
/// Sets a project's progress by hand, or puts it back to following its requirements, through PUT
/// /api/projects/{id}/progress once confirmed. The percentage is the user's own; requirements leave a progress set by
/// hand alone until it is put back.
/// </summary>
public sealed class ProposeProjectProgressTool(IProjectService projects, IProjectStatusService statuses)
    : ProtonActionTool<ProjectProgressInput, ProjectProgressArgs>
{
    public override string Name => "propose_project_progress";

    public override string Description =>
        "Propose setting a project's progress by hand to the percentage the user said (requirements then leave it alone), or " +
        "putting it back to following the project's requirements (automatic). Not on a completed or archived project. " +
        "Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.SetProgress));

    protected override async Task<(ProjectProgressArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ProjectProgressInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.ProgressPct is null != input.Automatic)
        {
            throw new ProtonToolInputException("Give progress_pct to set it by hand, or automatic to put it back: one of the two.");
        }

        if (input.ProgressPct is { } pct)
        {
            MoneyText.RequireGiven(context, pct);
        }

        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        ProjectProgressRules.CheckSettable(project.Status).ThrowIfDenied();
        var byHand = project.ProgressSetAt is not null;
        if (input.Automatic && !byHand)
        {
            throw new ProtonToolInputException("Its progress already follows its requirements.");
        }

        var after = input.ProgressPct is { } given ? $"{given}% (set by hand)" : "follows its requirements";
        return (new ProjectProgressArgs(project.Id, project.ProgressPct, byHand, new SetProjectProgressRequest { ProgressPct = input.ProgressPct }),
            new ProtonPreview(input.Automatic ? $"Put {project.Title}'s progress back to its requirements" : $"Set {project.Title}'s progress to {input.ProgressPct}%",
                [new ProtonChange("Progress", $"{project.ProgressPct}%{(byHand ? " (set by hand)" : "")}", after)],
                input.Automatic
                    ? "It is worked out from the requirements again at once."
                    : "Requirements leave it alone until it is put back to following them."),
            ProjectText.Ref(project));
    }

    protected override object RequestOf(ProjectProgressArgs args) => args.Request;

    // back to the progress it had: by hand at that percentage, or following its requirements again
    protected override ProjectProgressInput UndoOf(ProjectProgressArgs args) => args.WasByHand
        ? new() { ProjectId = args.ProjectId, ProgressPct = args.WasPct }
        : new() { ProjectId = args.ProjectId, Automatic = true };

    protected override async Task<ProtonActionDone> ExecuteAsync(ProjectProgressArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await projects.GetAsync(args.ProjectId, cancellationToken);
        if (current.ProgressPct != args.WasPct || current.ProgressSetAt is not null != args.WasByHand)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The project's progress changed since Proton proposed this. Ask again.");
        }

        var project = await statuses.SetProgressAsync(args.ProjectId, args.Request, cancellationToken);
        return new ProtonActionDone($"{project.Title} is at {project.ProgressPct}%{(project.ProgressSetAt is null ? ", following its requirements" : "")}.",
            "project", project.Id, [ProjectText.Ref(project)]);
    }

    // the project's own page, where its progress shows
    protected override ProtonResultPlace PlaceOf(ProjectProgressArgs args, ProtonActionDone done) => ProtonResultPlace.Of(done.Refs[0]);
}

/// <param name="Before">The details when proposed: if someone changed them since, the update is refused, not applied over theirs.</param>
public sealed record UpdateProjectArgs(long ProjectId, UpdateProjectRequest Request, UpdateProjectRequest Before);

public sealed record UpdateProjectInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    public string? Title { get; init; }

    public string? Description { get; init; }

    public string? Location { get; init; }

    [Description("The new project type, by its name in the company's list (villa, apartment, interior, ...); an empty string removes it.")]
    public string? ProjectType { get; init; }

    [Description("The new area in m², as the user gave it.")]
    public decimal? AreaM2 { get; init; }

    [Description("Remove the area.")]
    public bool ClearArea { get; init; }

    public DateOnly? TargetDate { get; init; }

    [Description("Remove the target date.")]
    public bool ClearTargetDate { get; init; }

    [Description("The new owner (an admin of the project's domain, or a super admin; id from find).")]
    public long? OwnerId { get; init; }

    [Description("The new project code: ID26Q4001, not used by another project of its business.")]
    public string? ProjectCode { get; init; }

    [Description("The new building code: 1 to 10 letters or digits, usually the name's initials.")]
    public string? BuildingCode { get; init; }

    [Description("The new colour its tile and work are drawn in, by its palette name: raspberry, rose, cocoa, burgundy, dusty rose, " +
        "oxblood, coral, terracotta, brick, chestnut, copper, taupe, walnut, ochre, olive, moss, sage, jade, forest, lagoon, petrol, " +
        "turquoise, slate, steel, navy, dusk, storm, aubergine, mulberry, heather; or a hex colour like #2A7F62 when the user gives one.")]
    public string? Color { get; init; }
}

/// <summary>Changes a project's details or owner, through PUT /api/projects/{id} once confirmed. Money is not part of it.</summary>
public sealed class ProposeUpdateProjectTool(IProjectService projects, IEmployeeService employees, IProjectTypeService types)
    : ProtonActionTool<UpdateProjectInput, UpdateProjectArgs>
{
    public override string Name => "propose_update_project";

    public override string Description =>
        "Propose changing a project's title, codes, description, location, type, area, target date, colour or owner. Revenue, client and pricing " +
        "are changed in the app. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Update));

    protected override async Task<(UpdateProjectArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        UpdateProjectInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        var before = ProjectText.RequestOf(project);
        var known = await types.ListAsync(false, cancellationToken);
        var after = before with
        {
            Title = input.Title?.Trim() ?? before.Title,
            ProjectCode = input.ProjectCode is { } code ? await ProjectText.FreeCodeAsync(projects, project.Domain, code, project.Id, cancellationToken) : before.ProjectCode,
            BuildingCode = input.BuildingCode is { } building ? ProjectText.BuildingCode(building) : before.BuildingCode,
            Description = input.Description ?? before.Description,
            Location = input.Location ?? before.Location,
            ProjectTypeId = input.ProjectType is null ? before.ProjectTypeId
                : input.ProjectType.Trim().Length == 0 ? 0
                : string.Equals(input.ProjectType.Trim(), project.Type?.Name, StringComparison.OrdinalIgnoreCase) ? before.ProjectTypeId
                : ProjectText.TypeId(known, input.ProjectType),
            AreaM2 = input.ClearArea ? 0 : input.AreaM2 is { } area ? ProjectText.Area(area) : before.AreaM2,
            TargetDate = input.ClearTargetDate ? null : input.TargetDate ?? before.TargetDate,
            OwnerId = input.OwnerId ?? before.OwnerId,
            Tint = input.Color is { } color ? ProjectText.Color(color) : before.Tint,
        };

        var changes = new List<ProtonChange>();
        Add(changes, "Title", before.Title, after.Title);
        Add(changes, "Project code", before.ProjectCode, after.ProjectCode);
        Add(changes, "Building code", before.BuildingCode, after.BuildingCode);
        Add(changes, "Description", ProtonText.Cut(before.Description, 200), ProtonText.Cut(after.Description, 200));
        Add(changes, "Location", before.Location, after.Location);
        Add(changes, "Type", project.Type?.Name,
            after.ProjectTypeId == before.ProjectTypeId ? project.Type?.Name : ProjectText.TypeName(known, after.ProjectTypeId));
        Add(changes, "Area", ProjectText.AreaText(before.AreaM2), ProjectText.AreaText(after.AreaM2));
        Add(changes, "Target date", ProjectText.Date(before.TargetDate), ProjectText.Date(after.TargetDate));
        Add(changes, "Colour", ProjectText.ColorName(before.Tint), ProjectText.ColorName(after.Tint));
        if (after.OwnerId != before.OwnerId)
        {
            var owner = await employees.GetAsync(after.OwnerId, cancellationToken);
            changes.Add(new ProtonChange("Owner", project.Owner.Name, $"{owner.FirstName} {owner.LastName}".Trim()));
        }

        if (changes.Count == 0)
        {
            throw new ProtonToolInputException("Nothing would change: say what should be different.");
        }

        return (new UpdateProjectArgs(project.Id, after, before),
            new ProtonPreview($"Change {project.Title}", changes, after.OwnerId != before.OwnerId ? "The new owner is notified." : null),
            ProjectText.Ref(project));
    }

    protected override object RequestOf(UpdateProjectArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(UpdateProjectArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await projects.GetAsync(args.ProjectId, cancellationToken);
        if (ProjectText.RequestOf(current) != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The project changed since Proton proposed this. Ask again.");
        }

        var project = await projects.UpdateAsync(args.ProjectId, args.Request, cancellationToken);
        return new ProtonActionDone($"Updated {project.Title}.", "project", project.Id, [ProjectText.Ref(project)]);
    }

    // the project's own page, where its details show
    protected override ProtonResultPlace PlaceOf(UpdateProjectArgs args, ProtonActionDone done) => ProtonResultPlace.Of(done.Refs[0]);

    private static void Add(List<ProtonChange> changes, string label, string? before, string? after)
    {
        if (!string.Equals(before ?? "", after ?? "", StringComparison.Ordinal))
        {
            changes.Add(new ProtonChange(label, string.IsNullOrEmpty(before) ? "none" : before, string.IsNullOrEmpty(after) ? "none" : after));
        }
    }
}

public sealed record CreateProjectArgs(CreateProjectRequest Request);

public sealed record CreateProjectInput : ProtonActionInput
{
    public required string Title { get; init; }

    [Description("The client it is for (id from find). Required unless it is internal. An Execution client's project is an Execution site.")]
    public long? ClientId { get; init; }

    [Description("A Design project with no client and no revenue. Execution sites are always client work.")]
    public bool Internal { get; init; }

    [Description("The owner (an admin of the project's business or a super admin). Leave out to make the user the owner.")]
    public long? OwnerId { get; init; }

    [Description("An Execution site only, optional: the employees who oversee it and write its daily logs (ids from find), active Execution employees. They can be added later.")]
    public IReadOnlyList<long>? StaffIds { get; init; }

    [Description("A Design client project only, required: the departments working on it (ids from list_teams), in equal shares to start.")]
    public IReadOnlyList<long>? DepartmentIds { get; init; }

    public DateOnly? TargetDate { get; init; }

    public string? Description { get; init; }

    public string? Location { get; init; }

    [Description("The project type, by its name in the company's list (villa, apartment, interior, ...), when the user says it.")]
    public string? ProjectType { get; init; }

    [Description("The area in m², when the user gives it.")]
    public decimal? AreaM2 { get; init; }

    [Description("Only when the user gives one: ID26Q4001. Left out, it gets the next code of this quarter in its business.")]
    public string? ProjectCode { get; init; }

    [Description("Only when the user gives one: 1 to 10 letters or digits. Left out, it is the name's initials.")]
    public string? BuildingCode { get; init; }
}

/// <summary>
/// Creates a Design project or an Execution site, through POST /api/projects once confirmed. Without money: a Design
/// project's revenue, and a site's BOQs, rates and crew defaults, are set up afterwards.
/// </summary>
public sealed class ProposeCreateProjectTool(
    IProjectService projects, IClientService clients, IEmployeeService employees, IProjectDepartmentRepository departments, IProjectTypeService types)
    : ProtonActionTool<CreateProjectInput, CreateProjectArgs>
{
    public override string Name => "propose_create_project";

    public override string Description =>
        "Propose creating a Design project for a client (or an internal one), or an Execution site for an Execution client, " +
        "with the staff who oversee it if they are known. No money is set here: a Design project's revenue, and a site's BOQs, " +
        "rates and crew defaults, come afterwards; a site's staff can too. Ask the user for the client if they didn't say. " +
        "Nothing changes until they confirm the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    protected override bool OpensByDefault => true;

    protected override string OpensLabel(CreateProjectArgs args, ProtonRef? target) => "the projects list";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Create));

    protected override async Task<(CreateProjectArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        CreateProjectInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        string clientName;
        var domain = DomainCodes.Design;
        if (input.Internal)
        {
            if (input.ClientId is not null)
            {
                throw new ProtonToolInputException("An internal project has no client: drop the client or make it a client project.");
            }

            clientName = "none (internal)";
        }
        else
        {
            var clientId = input.ClientId ?? throw new ProtonToolInputException("Which client is this project for? Or is it internal?");
            var client = await clients.GetAsync(clientId, cancellationToken);
            ProjectRules.CheckClient(client.IsArchived).ThrowIfDenied();
            clientName = client.DisplayName;
            domain = client.Domain;
        }

        // a site's staff, if any are named yet, are each an active Execution employee; a Design project has none
        var staffNames = new List<string>();
        if (domain == DomainCodes.Execution)
        {
            var staff = input.StaffIds ?? [];
            var candidates = new List<SiteTeamRules.Candidate>();
            foreach (var id in staff.Distinct())
            {
                var person = await employees.GetAsync(id, cancellationToken);
                var name = $"{person.FirstName} {person.LastName}".Trim();
                candidates.Add(new SiteTeamRules.Candidate(person.Id, name, person.Role, person.Domain, person.Status));
                staffNames.Add(name);
            }

            SiteTeamRules.CheckStaff(staff, candidates).ThrowIfDenied();
        }
        else if (input.StaffIds is { Count: > 0 })
        {
            throw new ProtonToolInputException("Only an Execution site has staff.");
        }

        // a Design client project has its departments, which split its budget
        var departmentIds = input.DepartmentIds ?? [];
        if (domain == DomainCodes.Design && !input.Internal && departmentIds.Count == 0)
        {
            throw new ProtonToolInputException("Which departments work on this project? Ask the user, then pass their ids (list_teams).");
        }

        var chosenDepartments = await departments.CandidatesAsync(departmentIds, cancellationToken);
        ProjectDepartmentRules.CheckChosen(domain, departmentIds, chosenDepartments).ThrowIfDenied();

        var ownerName = "you";
        if (input.OwnerId is { } ownerId)
        {
            var owner = await employees.GetAsync(ownerId, cancellationToken);
            ownerName = $"{owner.FirstName} {owner.LastName}".Trim();
        }

        // the card shows the codes it will be saved with
        var projectCode = input.ProjectCode is { } code
            ? await ProjectText.FreeCodeAsync(projects, domain, code, null, cancellationToken)
            : (await projects.NextCodeAsync(new NextProjectCodeQuery { Domain = domain }, cancellationToken)).ProjectCode;
        var buildingCode = input.BuildingCode is { } building ? ProjectText.BuildingCode(building) : ProjectCodeRules.BuildingCodeOf(input.Title);
        var known = await types.ListAsync(false, cancellationToken);
        long? typeId = string.IsNullOrWhiteSpace(input.ProjectType) ? null : ProjectText.TypeId(known, input.ProjectType);
        var request = new CreateProjectRequest
        {
            Title = input.Title.Trim(),
            ProjectCode = projectCode,
            BuildingCode = buildingCode,
            Description = input.Description,
            Location = input.Location,
            ProjectTypeId = typeId,
            AreaM2 = input.AreaM2 is { } area ? ProjectText.Area(area) : null,
            DomainCode = domain,
            BillingType = input.Internal ? BillingType.Internal : BillingType.Client,
            ClientId = input.ClientId,
            OwnerId = input.OwnerId,
            TargetDate = input.TargetDate,
            StaffIds = domain == DomainCodes.Execution ? input.StaffIds : null,
            DepartmentIds = domain == DomainCodes.Design && departmentIds.Count > 0 ? departmentIds : null,
        };

        var sameName = await projects.ListAsync(new ProjectListQuery { Search = request.Title, Domain = domain, PageSize = 25 }, cancellationToken);
        var duplicate = sameName.Items.Any(p => p.Title.Equals(request.Title, StringComparison.OrdinalIgnoreCase));

        var changes = new List<ProtonChange>
        {
            new("Name", null, request.Title),
            new("Code", null, ProjectCodeRules.Full(projectCode, buildingCode)),
            new("Client", null, clientName),
            new("Owner", null, ownerName),
            new("Status", null, "Active"),
            new("Start date", null, ProjectText.Date(context.Today)),
            new("Target date", null, ProjectText.Date(request.TargetDate)),
        };
        if (staffNames.Count > 0)
        {
            changes.Add(new ProtonChange("Site staff", null, string.Join(", ", staffNames)));
        }
        if (chosenDepartments.Count > 0)
        {
            changes.Add(new ProtonChange("Departments", null, string.Join(", ", chosenDepartments.Select(d => d.Name).Order())));
        }
        if (!string.IsNullOrWhiteSpace(request.Location))
        {
            changes.Add(new ProtonChange("Location", null, request.Location));
        }

        if (request.ProjectTypeId is not null)
        {
            changes.Add(new ProtonChange("Type", null, ProjectText.TypeName(known, request.ProjectTypeId)!));
        }

        if (request.AreaM2 is not null)
        {
            changes.Add(new ProtonChange("Area", null, ProjectText.AreaText(request.AreaM2)!));
        }

        if (!string.IsNullOrWhiteSpace(request.Description))
        {
            changes.Add(new ProtonChange("Description", null, ProtonText.Cut(request.Description, 200)!));
        }

        var site = domain == DomainCodes.Execution;
        var kind = site ? "an Execution site" : "a Design project";
        var note = (duplicate ? $"{(site ? "An Execution site" : "A Design project")} called \"{request.Title}\" already exists. " : "")
            + (site ? "Its work price comes from the BOQs agreed on it; its rates and crew defaults are set on the site."
                : input.Internal ? "" : "Revenue isn't set by Proton: add it on the project page.");
        return (new CreateProjectArgs(request), new ProtonPreview($"Create {kind}", changes, note.Length > 0 ? note.Trim() : null), null);
    }

    protected override object RequestOf(CreateProjectArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(CreateProjectArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.CreateAsync(args.Request, cancellationToken);
        return new ProtonActionDone($"Created the project {project.Title}.", "project", project.Id, [ProjectText.Ref(project)]);
    }

    // the projects list of its business (a Design project or an Execution site), where the new project now is
    protected override ProtonResultPlace PlaceOf(CreateProjectArgs args, ProtonActionDone done)
        => ProtonResultPlace.InList(ProtonPage.Projects, ProtonSpot.ProjectsList, done, done.Refs.FirstOrDefault()?.Domain);
}

internal static class ProjectText
{
    public static ProtonRef Ref(ProjectResponse p) => new(ProtonRefType.Project, p.Id, p.Title, p.Domain);

    public static UpdateProjectRequest RequestOf(ProjectResponse p) => new()
    {
        Title = p.Title,
        Description = p.Description,
        Location = p.Location,
        ProjectTypeId = p.Type?.Id,
        AreaM2 = p.AreaM2,
        Icon = p.Icon,
        Tint = p.Tint,
        TargetDate = p.TargetDate,
        OwnerId = p.Owner.Id,
        ProjectCode = p.ProjectCode,
        BuildingCode = p.BuildingCode,
    };

    /// <summary>A project code the user gave, in capitals, when it has the right form and no other project of the domain has it.</summary>
    public static async Task<string> FreeCodeAsync(
        IProjectService projects, string domain, string code, long? projectId, CancellationToken cancellationToken)
    {
        if (!ProjectCodeRules.IsProjectCode(code))
        {
            throw new ProtonToolInputException($"Project code: {ProjectCodeRules.ProjectCodeMessage}");
        }

        var check = await projects.NextCodeAsync(new NextProjectCodeQuery { Domain = domain, Check = code, ProjectId = projectId }, cancellationToken);
        return check.TakenBy is { } holder
            ? throw new ProtonToolInputException($"{ProjectCodeRules.Clean(code)} is already the code of {holder.Title}. The next free one is {check.ProjectCode}.")
            : ProjectCodeRules.Clean(code);
    }

    public static string BuildingCode(string code)
        => ProjectCodeRules.IsBuildingCode(code)
            ? ProjectCodeRules.Clean(code)
            : throw new ProtonToolInputException($"Building code: {ProjectCodeRules.BuildingCodeMessage}");

    /// <summary>A palette colour by its name, or a hex colour as given.</summary>
    public static string Color(string color)
        => ProjectColorRules.HexOf(color)
            ?? (ProjectColorRules.IsColor(color) ? color.Trim().ToUpperInvariant() : throw new ProtonToolInputException($"Colour: {ProjectColorRules.ColorMessage}"));

    public static string? ColorName(string? hex) => ProjectColorRules.NameOf(hex) is { } name ? $"{name} ({hex})" : hex;

    /// <summary>The project type the user named, among those that can be picked.</summary>
    public static long TypeId(IReadOnlyList<ProjectTypeResponse> types, string name)
        => types.FirstOrDefault(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new ProtonToolInputException(types.Count == 0
                ? "There are no project types to pick from."
                : $"There is no project type called {name.Trim()}. The types are: {string.Join(", ", types.Select(t => t.Name))}.");

    public static string? TypeName(IReadOnlyList<ProjectTypeResponse> types, long? id)
        => id is null or 0 ? null : types.FirstOrDefault(t => t.Id == id)?.Name ?? "a type";

    /// <summary>An area the user gave, in m², as the project form takes it.</summary>
    public static decimal Area(decimal area)
        => area > 0 && area <= ProjectRules.MaxAreaM2
            ? decimal.Round(area, 2)
            : throw new ProtonToolInputException("The area must be above 0 and at most 1,000,000 m².");

    public static string? AreaText(decimal? area)
        => area is > 0 ? $"{area.Value.ToString("#,0.##", CultureInfo.InvariantCulture)} m²" : null;

    public static string Status(ProjectStatus status) => status == ProjectStatus.Hold ? "On hold" : status.ToString();

    public static string Date(DateOnly? day) => day?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "none";
}
