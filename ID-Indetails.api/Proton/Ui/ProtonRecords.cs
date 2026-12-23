using ID_Indetails.api.Controllers;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Messaging.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Website.Abstraction;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>
/// Reads one record exactly as its own GET endpoint would for this user: the endpoint's policies first, then the
/// service's domain checks. Proton names a record on screen (opens it, offers it, says the user is looking at it) only
/// after this has found it, so an id the user can't see never turns into a name or a page. Projects, clients, people,
/// teams and website projects are read here; every other kind by its area's <see cref="IProtonRecordReader"/>.
/// </summary>
public sealed class ProtonRecords(
    IProjectService projects,
    IClientService clients,
    IEmployeeService employees,
    IMessagingService messaging,
    IWebsiteProjectService websiteProjects,
    IEnumerable<IProtonRecordReader> readers)
{
    public static readonly ProtonEndpoint ProjectGet = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Get));
    public static readonly ProtonEndpoint ClientGet = ProtonEndpoint.Of<ClientsController>(nameof(ClientsController.Get));
    public static readonly ProtonEndpoint PersonGet = ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.Get));
    public static readonly ProtonEndpoint Chats = ProtonEndpoint.OfRuleBased<MessagesController>(nameof(MessagesController.Conversations));
    public static readonly ProtonEndpoint WebsiteProjectGet = ProtonEndpoint.Of<WebsiteController>(nameof(WebsiteController.Project));

    public static ProtonEndpoint EndpointOf(ProtonRefType type) => type switch
    {
        ProtonRefType.Project => ProjectGet,
        ProtonRefType.Client => ClientGet,
        ProtonRefType.Person => PersonGet,
        ProtonRefType.Team => Chats,
        ProtonRefType.WebsiteProject => WebsiteProjectGet,
        _ => ProtonTargets.Records[type].Get,
    };

    /// <summary>The record, or null when it doesn't exist, this user may not see it or nothing reads its kind yet.</summary>
    public async Task<ProtonRef?> FindAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        try
        {
            return (await OpenAsync(type, id, context, cancellationToken))?.Record;
        }
        catch (ProtonToolInputException)
        {
            return null;
        }
    }

    /// <summary>
    /// The record and what opens it in the app, or null when it doesn't exist or this user may not see it. Throws
    /// <see cref="ProtonToolInputException"/> for a kind nothing reads yet, or one in an area the user doesn't have.
    /// </summary>
    public async Task<ProtonOpenable?> OpenAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (ProtonTargets.FirstKinds.Contains(type))
        {
            var record = await ReadFirstAsync(type, id, context, cancellationToken);
            return record is null ? null : new ProtonOpenable(record, ProtonUiCommand.Open(record));
        }

        var kind = ProtonTargets.Records[type];
        if (kind.Area is { } area && !context.Access.VisibleDomains.Contains(area))
        {
            throw new ProtonToolInputException($"This user doesn't have the area a {kind.Noun} is in.");
        }

        var reader = readers.FirstOrDefault(r => r.Reads(type))
            ?? throw new ProtonToolInputException($"A {kind.Noun} can't be opened yet.");
        if (id <= 0 || !await context.CanCallAsync(kind.Get))
        {
            return null;
        }

        try
        {
            return await reader.ReadAsync(type, id, context, cancellationToken);
        }
        catch (Exception exception) when (exception is NotFoundException or ForbiddenException)
        {
            return null;
        }
    }

    private async Task<ProtonRef?> ReadFirstAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (id <= 0 || !await context.CanCallAsync(EndpointOf(type)))
        {
            return null;
        }

        try
        {
            switch (type)
            {
                case ProtonRefType.Project:
                    var project = await projects.GetAsync(id, cancellationToken);
                    return new ProtonRef(ProtonRefType.Project, project.Id, project.Title, project.Domain);
                case ProtonRefType.Client:
                    var client = await clients.GetAsync(id, cancellationToken);
                    return new ProtonRef(ProtonRefType.Client, client.Id, client.DisplayName, client.Domain);
                case ProtonRefType.Team:
                    // only a team chat the user is in
                    var team = (await messaging.ConversationsAsync(cancellationToken)).Select(c => c.Team).FirstOrDefault(t => t?.Id == id);
                    return team is null ? null : new ProtonRef(ProtonRefType.Team, team.Id, team.Name, team.Domain);
                case ProtonRefType.WebsiteProject:
                    var shown = await websiteProjects.GetAsync(id, cancellationToken);
                    return new ProtonRef(ProtonRefType.WebsiteProject, shown.Id, shown.Title, Constants.DomainCodes.Website);
                case ProtonRefType.Person:
                    var person = await employees.GetAsync(id, cancellationToken);
                    return new ProtonRef(ProtonRefType.Person, person.Id, $"{person.FirstName} {person.LastName}".Trim(), person.Domain);
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Read by its area's reader.");
            }
        }
        catch (Exception exception) when (exception is NotFoundException or ForbiddenException)
        {
            return null;
        }
    }
}
