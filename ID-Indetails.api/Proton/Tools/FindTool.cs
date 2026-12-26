using System.ComponentModel;
using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Clients;
using ID_Indetails.api.DTO.Request.Employees;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Services.Website.Abstraction;
using ID_Indetails.api.Validators.Employees;

namespace ID_Indetails.api.Proton.Tools;

public sealed record FindInput
{
    [Description("The name or part of it, or a project's code, as the user said it: \"Alpha\", \"the CRM project\", \"ID26Q4001\", \"John\".")]
    public required string Text { get; init; }

    [Description("What to look for. Leave out to look for projects, clients and people; name the kind for anything else (social_post, social_campaign, talent_job…: the kinds find searches are in its description).")]
    public IReadOnlyList<ProtonRefType>? Types { get; init; }
}

public sealed record FoundRecord(ProtonRefType Type, long Id, string Name, string? Domain, string? Detail);

/// <param name="Closest">
/// Only when nothing matched: records whose names are spelled or sound nearly like what was asked for. Guesses, kept
/// apart from <paramref name="Matches"/>.
/// </param>
public sealed record FindResult(IReadOnlyList<FoundRecord> Matches, IReadOnlyList<ProtonRefType> NotAllowed, IReadOnlyList<FoundRecord>? Closest = null)
{
    /// <summary>Without it a name that isn't open to the user was taken for one spelled wrong.</summary>
    public string? Note => NotAllowed.Count == 0 ? null
        : $"This user may not see any {string.Join(" or ", NotAllowed.Select(t => ProtonTargets.Name(t).Replace('_', ' ')))} records, so none were looked through. If the name may be one of those, say that kind isn't "
          + "open to them: a fuller name or another spelling won't change it, and neither will another page.";
}

/// <summary>
/// Turns a name into ids through the same list endpoints the app's search boxes use. Filler words are dropped, and
/// when the whole phrase matches nothing each significant word is tried on its own. When that finds nothing either, the
/// names the user can see are compared with what was asked for (<see cref="ProtonNameMatch"/>): a name typed or heard
/// wrong still leads to its record, offered as a guess.
/// </summary>
public sealed class FindTool(
    IProjectService projects, IClientService clients, IEmployeeService employees, IWebsiteProjectService websiteProjects,
    IEnumerable<IProtonRecordReader> readers)
    : ProtonReadTool<FindInput>
{
    private const int PerType = 8;

    /// <summary>How many names of a kind are compared when nothing matched: the first pages of its list.</summary>
    private const int ComparedPerType = 300;

    private const int ClosestShown = 3;

    private static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "our", "my", "his", "her", "their", "of", "for", "and", "project", "projects",
        "client", "clients", "person", "employee", "called", "named", "site", "website",
    };

    private static readonly ProtonEndpoint ProjectList = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.List));
    private static readonly ProtonEndpoint ClientList = ProtonEndpoint.Of<ClientsController>(nameof(ClientsController.List));
    private static readonly ProtonEndpoint PeopleList = ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List));
    private static readonly ProtonEndpoint WebsiteProjectList = ProtonEndpoint.Of<WebsiteController>(nameof(WebsiteController.Projects));

    /// <summary>Looked for unless the call says otherwise: website projects only when asked for by name.</summary>
    private static readonly ProtonRefType[] ByDefault = [ProtonRefType.Project, ProtonRefType.Client, ProtonRefType.Person];

    /// <summary>The kinds find looks through.</summary>
    public static IReadOnlyList<ProtonRefType> Searched { get; } = ProtonTargets.Records
        .Where(r => r.Value.Search is not null || ByDefault.Contains(r.Key)).Select(r => r.Key).Append(ProtonRefType.WebsiteProject).Distinct().ToList();

    /// <summary>Built once from the catalog, so it stays the same for every turn (it is sent with each one, cached).</summary>
    private static readonly string Described =
        "Find projects (by name or by code: ID26Q4001-VK, ID26Q4001 or VK), clients or people by name and get their ids, " +
        "or any other kind named in types: " +
        string.Join(", ", ProtonTargets.Records.Where(r => r.Value.Search is not null && r.Key is not (ProtonRefType.Project or ProtonRefType.Client or ProtonRefType.Person))
            .Select(r => $"{ProtonTargets.Name(r.Key)} ({r.Value.Noun})")) +
        ". Use it before any other tool whenever the user names something. Several matches: ask the " +
        "user which one. No match: `closest` may hold records whose names are spelled or sound nearly the same (a name " +
        "typed or heard wrong). When one of them is plainly what the user meant, go on with it and say which you took " +
        "it for; when it isn't plain, ask. Nothing close either: say so.";

    public override string Name => "find";

    public override string Description => Described;

    /// <summary>The kinds find looks through: the schema offers only these, not every kind a link can name.</summary>
    private static readonly JsonObject Schema = SchemaWithSearchedKinds();

    public override JsonObject InputSchema => (JsonObject)Schema.DeepClone();

    private static JsonObject SchemaWithSearchedKinds()
    {
        var searched = Searched.Select(ProtonTargets.Name).ToHashSet(StringComparer.Ordinal);
        var schema = ProtonJson.SchemaOf(typeof(FindInput));
        var kinds = schema["properties"]!["types"]!["items"]!;
        kinds["enum"] = new JsonArray(kinds["enum"]!.AsArray().Select(k => k!.GetValue<string>()).Where(searched.Contains).Select(k => (JsonNode)k).ToArray());
        return schema;
    }

    // anyone who uses Proton, service staff included (they see no projects): each kind is searched through its own list
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override ProtonShown ShownOf(FindInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Nowhere("a search: open the record it found");

    protected override async Task<ProtonToolOutput> RunAsync(FindInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var words = input.Text
            .Split([' ', ',', '.', '\'', '"', '?', '!'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !Filler.Contains(w) && !w.Equals("'s", StringComparison.Ordinal))
            .Select(w => w.EndsWith("'s", StringComparison.Ordinal) ? w[..^2] : w)
            .ToList();
        if (words.Count == 0)
        {
            throw new ProtonToolInputException("Give a name to look for.");
        }

        // teams are found among the user's own chats, by find_recipient
        var types = (input.Types is { Count: > 0 } ? input.Types.Distinct() : ByDefault).Where(t => t != ProtonRefType.Team);
        var matches = new List<FoundRecord>();
        var notAllowed = new List<ProtonRefType>();
        var searched = new List<ProtonRefType>();
        foreach (var type in types)
        {
            if (!ProtonTargets.FirstKinds.Contains(type) && ProtonTargets.Records[type] is { Search: null } unsearched)
            {
                throw new ProtonToolInputException($"find doesn't look for a {unsearched.Noun} by name: its id comes from {unsearched.IdsFrom ?? "the page it is on"}.");
            }

            if (!await SearchesAsync(type, context))
            {
                notAllowed.Add(type);
                continue;
            }

            var found = await SearchAsync(type, string.Join(' ', words), context, cancellationToken);
            foreach (var word in words.Where(w => w.Length >= 3).OrderByDescending(w => w.Length))
            {
                if (found.Count > 0)
                {
                    break;
                }

                found = await SearchAsync(type, word, context, cancellationToken);
            }

            matches.AddRange(found);
            searched.Add(type);
        }

        var phrase = string.Join(' ', words);
        if (matches.Count == 0)
        {
            var close = await ClosestAsync(searched, phrase, context, cancellationToken);
            // guesses name no record: no links under the answer until the user or a card settles which one
            return new ProtonToolOutput(new FindResult([], notAllowed, close.Count > 0 ? close : null), []);
        }

        var ranked = matches
            .DistinctBy(m => (m.Type, m.Id))
            .OrderBy(m => Rank(m.Name, phrase))
            .Take(PerType)
            .ToList();
        return new ProtonToolOutput(
            new FindResult(ranked, notAllowed),
            ranked.Select(m => new ProtonRef(m.Type, m.Id, m.Name, m.Domain)).ToList());
    }

    /// <summary>The names nearest to what was asked for, among the records of each kind the caller can list.</summary>
    private async Task<IReadOnlyList<FoundRecord>> ClosestAsync(
        IReadOnlyList<ProtonRefType> types, string phrase, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var all = new List<FoundRecord>();
        foreach (var type in types)
        {
            for (var page = 1; all.Count(r => r.Type == type) < ComparedPerType; page++)
            {
                var rows = await SearchAsync(type, null, context, cancellationToken, page, EmployeeListQueryValidator.MaxPageSize);
                all.AddRange(rows);
                // the website's projects and the areas' kinds are read in one go
                if (rows.Count < EmployeeListQueryValidator.MaxPageSize || type is not (ProtonRefType.Project or ProtonRefType.Client or ProtonRefType.Person))
                {
                    break;
                }
            }
        }

        return ProtonNameMatch.Closest(phrase, all, r => r.Name, ClosestShown);
    }

    /// <summary>Whether this user may look through a kind: its area is theirs, and so is its list.</summary>
    public static async Task<bool> SearchesAsync(ProtonRefType type, ProtonToolContext context)
        => context.Access.CanSee(ProtonTargets.Records[type].Area) && await context.CanCallAsync(EndpointOf(type));

    private static ProtonEndpoint EndpointOf(ProtonRefType type) => type switch
    {
        ProtonRefType.Project => ProjectList,
        ProtonRefType.Client => ClientList,
        ProtonRefType.Person => PeopleList,
        ProtonRefType.WebsiteProject => WebsiteProjectList,
        _ => ProtonTargets.Records[type].Search!,
    };

    private static int Rank(string name, string phrase)
        => name.Equals(phrase, StringComparison.OrdinalIgnoreCase) ? 0
            : name.StartsWith(phrase, StringComparison.OrdinalIgnoreCase) ? 1
            : name.Contains(phrase, StringComparison.OrdinalIgnoreCase) ? 2
            : 3;

    private async Task<List<FoundRecord>> SearchAsync(
        ProtonRefType type, string? search, ProtonToolContext context, CancellationToken cancellationToken, int page = 1, int pageSize = PerType)
    {
        switch (type)
        {
            case ProtonRefType.Project:
            {
                var query = new ProjectListQuery { Search = search, Page = page, PageSize = pageSize };
                await context.ValidateAsync(query, cancellationToken);
                var found = await projects.ListAsync(query, cancellationToken);
                return found.Items
                    .Select(p => new FoundRecord(type, p.Id, p.Title, p.Domain, $"{p.Code}, {p.Status}, client: {p.Client?.DisplayName ?? "internal"}"))
                    .ToList();
            }
            case ProtonRefType.Client:
            {
                var query = new ClientListQuery { Search = search, IncludeArchived = true, Page = page, PageSize = pageSize };
                await context.ValidateAsync(query, cancellationToken);
                var found = await clients.ListAsync(query, cancellationToken);
                return found.Items
                    .Select(c => new FoundRecord(type, c.Id, c.DisplayName, c.Domain, c.IsArchived ? "archived" : $"{c.ProjectCount} projects"))
                    .ToList();
            }
            case ProtonRefType.WebsiteProject:
            {
                // the website's projects are few: the list is read whole and matched here, as its page does
                var list = await websiteProjects.ListAsync(cancellationToken);
                return list.Projects
                    .Where(p => search is null || p.Title.Contains(search, StringComparison.OrdinalIgnoreCase))
                    .Take(search is null ? ComparedPerType : PerType)
                    .Select(p => new FoundRecord(type, p.Id, p.Title, DomainCodes.Website, p.Published ? "website project, published" : "website project, draft"))
                    .ToList();
            }
            case ProtonRefType.Person:
            {
                var query = new EmployeeListQuery { Search = search, Page = page, PageSize = pageSize };
                await context.ValidateAsync(query, cancellationToken);
                var found = await employees.ListAsync(query, cancellationToken);
                return found.Items
                    .Select(e => new FoundRecord(type, e.Id, $"{e.FirstName} {e.LastName}".Trim(), e.Domain, $"{e.Role}, {e.Position ?? "no position"}"))
                    .ToList();
            }
            default:
            {
                // every other kind through its area's reader, as its page's list searches it
                var reader = readers.FirstOrDefault(r => r.Reads(type))
                    ?? throw new ProtonToolInputException($"find can't look for a {ProtonTargets.Records[type].Noun} yet.");
                return [.. await reader.SearchAsync(type, search ?? "", search is null ? ComparedPerType : pageSize, context, cancellationToken)];
            }
        }
    }
}
