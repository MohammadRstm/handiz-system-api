using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Request.Meetings;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Request.Requirements;
using ID_Indetails.api.DTO.Request.Teams;
using ID_Indetails.api.DTO.Request.WorkEntries;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// Design projects and work: a new project shows in its business's projects list, a change on its own page (on the tab
/// that shows it), a person's own work on their work page, and the departments and project types where they are kept.
/// </summary>
public sealed class DesignResultPlaceCases : IResultPlaceCases
{
    private static readonly ProtonResultPlace Teams = ProtonResultPlace.Either(
        new ProtonResultPlace.Surface(new OpenSurfaceInput { Surface = ProtonSurface.CompanyOverviewTab, Tab = ProtonCompanyTab.Teams }),
        new ProtonResultPlace.Surface(new OpenSurfaceInput { Surface = ProtonSurface.SettingsSection, Section = ProtonSettingsSection.Teams }));

    private static ProtonResultPlace TeamsIn(ProtonDomain domain) => ProtonResultPlace.Either(
        new ProtonResultPlace.Surface(new OpenSurfaceInput { Surface = ProtonSurface.CompanyOverviewTab, Tab = ProtonCompanyTab.Teams }),
        new ProtonResultPlace.Surface(new OpenSurfaceInput { Surface = ProtonSurface.SettingsSection, Section = ProtonSettingsSection.Teams, Domain = domain }));

    private static ProtonResultPlace MyWork => ProtonResultPlace.OnPage(ProtonPage.MyWork, "design");

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_change_project_status", new ProjectStatusArgs(7, ProjectStatusRules.Action.Hold),
            Done("project", 7, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7)),
        new("propose_project_progress", new ProjectProgressArgs(7, 10, false, new SetProjectProgressRequest()),
            Done("project", 7, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7)),
        new("propose_update_project", new UpdateProjectArgs(7, new UpdateProjectRequest(), new UpdateProjectRequest()),
            Done("project", 7, Project(7, "execution")), ProtonResultPlace.Of(ProtonRefType.Project, 7)),
        new("propose_create_project", new CreateProjectArgs(new CreateProjectRequest()),
            Done("project", 7, Project(7)), ProtonResultPlace.OnPage(ProtonPage.Projects, "design", spot: ProtonSpot.ProjectsList, rowId: 7), "a Design project"),
        new("propose_create_project", new CreateProjectArgs(new CreateProjectRequest()),
            Done("project", 8, Project(8, "execution")), ProtonResultPlace.OnPage(ProtonPage.Projects, "execution", spot: ProtonSpot.ProjectsList, rowId: 8), "an Execution site"),
        new("propose_project_lifecycle", new ProjectStatusArgs(7, ProjectStatusRules.Action.Complete),
            Done("project", 7, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7), "completing"),
        new("propose_project_lifecycle", new ProjectStatusArgs(7, ProjectStatusRules.Action.Reopen),
            Done("project", 7, Project(7, "execution")), ProtonResultPlace.Of(ProtonRefType.Project, 7), "reopening"),
        new("propose_project_lifecycle", new ProjectStatusArgs(7, ProjectStatusRules.Action.Archive),
            Done("project", 7, Project(7)), ProtonResultPlace.OnPage(ProtonPage.Projects, "design", spot: ProtonSpot.ProjectsList), "archiving leaves the list"),

        new("propose_add_requirement", new RequirementArgs(7, null, new SaveRequirementRequest(), null),
            Done("requirement", 3, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Requirements)),
        new("propose_update_requirement", new RequirementArgs(7, 3, new SaveRequirementRequest(), new SaveRequirementRequest()),
            Done("requirement", 3, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Requirements)),
        new("propose_set_requirement_done", new RequirementDoneArgs(7, 3, true),
            Done("requirement", 3, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Requirements)),

        new("propose_schedule_meeting", new MeetingArgs(7, null, new SaveMeetingRequest(), null),
            Done("meeting", 4, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Meetings)),
        new("propose_update_meeting", new MeetingArgs(7, 4, new SaveMeetingRequest(), new SaveMeetingRequest()),
            Done("meeting", 4, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Meetings), "on a project"),
        new("propose_update_meeting", new MeetingArgs(null, 4, new SaveMeetingRequest(), new SaveMeetingRequest()),
            Done("meeting", 4), ProtonResultPlace.OnPage(ProtonPage.Meetings), "a general meeting"),
        new("propose_meeting_notes", new MeetingNotesArgs(7, 4, new SaveMeetingNotesRequest(), null),
            Done("meeting", 4, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Meetings), "on a project"),
        new("propose_meeting_notes", new MeetingNotesArgs(null, 4, new SaveMeetingNotesRequest(), null),
            Done("meeting", 4), ProtonResultPlace.OnPage(ProtonPage.Meetings), "a general meeting"),
        new("propose_create_general_meeting", new GeneralMeetingArgs(new SaveGeneralMeetingRequest { Domain = "execution" }),
            Done("meeting", 4), ProtonResultPlace.OnPage(ProtonPage.Meetings, "execution"), "in a business"),
        new("propose_create_general_meeting", new GeneralMeetingArgs(new SaveGeneralMeetingRequest()),
            Done("meeting", 4), ProtonResultPlace.OnPage(ProtonPage.Meetings), "for the whole company"),

        new("propose_comment_work_entry", new CommentWorkEntryArgs(21, new AddWorkEntryCommentRequest()),
            Done("work_entry_comment", 5, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Timeline)),
        new("propose_log_work", new MyWorkArgs(null, new SaveWorkEntryRequest(), null), Done("work_entry", 21), MyWork),
        new("propose_update_my_work", new MyWorkArgs(21, new SaveWorkEntryRequest(), new SaveWorkEntryRequest()), Done("work_entry", 21), MyWork),
        new("propose_delete_my_work", new DeleteMyWorkArgs(21), Done("work_entry", 21), MyWork),
        new("propose_restore_my_work", new RestoreMyWorkArgs(21), Done("work_entry", 21), MyWork),
        new("propose_set_work_entry_scope", new SetWorkEntryScopeArgs(21, true),
            Done("work_entry", 21, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Contributors)),

        new("propose_project_departments", new ProjectDepartmentsArgs(7, new SetProjectDepartmentsRequest(), []),
            Done("project", 7, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Financials)),
        new("propose_department_shares", new DepartmentSharesArgs(7, new SetDepartmentSharesRequest(), []),
            Done("project", 7, Project(7)), ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Financials)),

        new("propose_project_type", new ProjectTypeArgs(ProtonLabelStep.Create, null, "", new ProjectTypeRequest(), null),
            Done("project_type", 2),
            new ProtonResultPlace.Surface(new OpenSurfaceInput { Surface = ProtonSurface.SettingsSection, Section = ProtonSettingsSection.Types })),

        new("propose_create_team", new CreateTeamArgs(new CreateTeamRequest { DomainCode = "design" }), Done("team", 2), TeamsIn(ProtonDomain.Design), "in Design"),
        new("propose_create_team", new CreateTeamArgs(new CreateTeamRequest { DomainCode = "execution" }), Done("team", 2), TeamsIn(ProtonDomain.Execution), "in Execution"),
        new("propose_rename_team", new RenameTeamArgs(2, new RenameTeamRequest(), "Old"), Done("team", 2), Teams),
        new("propose_delete_team", new DeleteTeamArgs(2), Done("team", 2), Teams),
    ];
}
