using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// A page open_page opens: what it needs, where it lives, and how it is described to the model.
/// </summary>
/// <param name="Label">What it is called when it opens ("the social media posts"): said back to the user.</param>
/// <param name="Words">
/// The model's gloss, at most about 12 words: what it is, the words people use for it, and what it is not where it is easy
/// to mistake for another target. The tool's description is built from these.
/// </param>
/// <param name="Endpoint">The endpoint whose permission it needs; null for pages every signed-in person has (the app's route still decides).</param>
/// <param name="Area">The service area (Website, Social media, Lead Search, Talent) the user must see; null for a business's or the company's.</param>
/// <param name="OnlyIn">The one business it is in, if only one.</param>
/// <param name="Company">It lives outside any business (the company area or a service area): it carries no domain.</param>
public sealed record ProtonPageSpec(
    string Label,
    string Words,
    ProtonEndpoint? Endpoint,
    string? Area = null,
    string? OnlyIn = null,
    bool Company = false)
{
    /// <summary>The tabs it opens on, each with the extra endpoint the tab needs (null: the page's own).</summary>
    public IReadOnlyDictionary<ProtonPageTab, ProtonEndpoint?> Tabs { get; init; } = new Dictionary<ProtonPageTab, ProtonEndpoint?>();

    /// <summary>The permission a tab's own page checks where no endpoint is only the tab's (the Reports page's money and entries).</summary>
    public IReadOnlyDictionary<ProtonPageTab, string> TabNeeds { get; init; } = new Dictionary<ProtonPageTab, string>();

    /// <summary>The business it is about, where people of another have it too: where the app doesn't show that business, it goes as well.</summary>
    public string? About { get; init; }

    /// <summary>
    /// Every area has it (messages, notifications, help, settings): it opens in the user's own area, a service area
    /// included, and the app keeps it in the area the user is in.
    /// </summary>
    public bool Everywhere { get; init; }

    /// <summary>Only employees have it (their own pages); an admin is told what they have instead.</summary>
    public bool EmployeeOnly { get; init; }

    /// <summary>It can show one project's part only (project_id).</summary>
    public bool TakesProject { get; init; }

    /// <summary>The permission its own filter by person needs, when it can show one person's part only (person_id); null when it can't.</summary>
    public string? TakesPerson { get; init; }

    /// <summary>The days its figures can open on; null when it has no period, or takes a year, month or day of its own.</summary>
    public ProtonPageDays? Days { get; init; }

    /// <summary>The switches it opens with.</summary>
    public IReadOnlySet<ProtonOpenOption> Options { get; init; } = new HashSet<ProtonOpenOption>();

    /// <summary>
    /// The app's own route rule beyond the endpoint, when it has one: why this user can't open the page (said to the
    /// model), or null when they can. A page the app would refuse never opens.
    /// </summary>
    public Func<UserAccess, string?>? Refuses { get; init; }
}

/// <summary>
/// One kind of record open_record opens: one thing with its own id and its own page or window (a post, a campaign, an
/// invoice). How it is read and searched is its area's <see cref="IProtonRecordReader"/>.
/// </summary>
/// <param name="Noun">What one is called ("social media post"): in what is said back and in errors.</param>
/// <param name="Words">The model's gloss, as <see cref="ProtonPageSpec.Words"/>.</param>
/// <param name="Get">The GET its page or window reads: who may open it.</param>
/// <param name="Search">The list endpoint <c>find</c> searches it through; null when find doesn't search it.</param>
/// <param name="IdsFrom">The read tool that gives its id when find can't search it ("get_social_posts"); null otherwise.</param>
/// <param name="Area">The service area the user must see; null when the record's own business decides.</param>
public sealed record ProtonRecordKind(
    string Noun,
    string Words,
    ProtonEndpoint Get,
    ProtonEndpoint? Search = null,
    string? IdsFrom = null,
    string? Area = null)
{
    /// <summary>
    /// The window that already shows one (an invoice's, a BOQ's): it opens through that surface, on the record's parent
    /// with the record as its item, so it is checked exactly as the window is. Null: the reader's own command.
    /// </summary>
    public ProtonSurface? Surface { get; init; }
}

/// <summary>A record read for this user, and what opens it in the app.</summary>
public sealed record ProtonOpenable(ProtonRef Record, ProtonUiCommand Command);

/// <summary>
/// One area's own rules for its windows, as their pages offer them: which record or item a window opens on, read
/// through its own service. Throws <see cref="Exceptions.Base.NotFoundException"/> for an item that isn't the record's
/// or the user's to see, and <see cref="ProtonToolInputException"/> for a window the record doesn't have.
/// </summary>
public interface IProtonSurfaceRules
{
    bool Checks(ProtonSurface surface);

    /// <summary>The item the window opens on (null for none), once the surface's endpoint and record were checked.</summary>
    Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Reads one kind of record exactly as its own GET endpoint would for this user (the endpoint's policies were checked
/// before), and searches them by name for <c>find</c> through the list its page searches. One per area.
/// </summary>
public interface IProtonRecordReader
{
    bool Reads(ProtonRefType type);

    /// <summary>
    /// The record and the command that opens it. Throws <see cref="Exceptions.Base.NotFoundException"/> or
    /// <see cref="Exceptions.Base.ForbiddenException"/> when it doesn't exist or isn't this user's to see: the two read the same.
    /// </summary>
    Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken);

    /// <summary>Records of this kind whose name holds <paramref name="text"/>, at most <paramref name="max"/>; empty when none.</summary>
    Task<IReadOnlyList<FoundRecord>> SearchAsync(ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken);
}

/// <summary>
/// One area's catalog: its pages, its forms and windows, and its record kinds. Each area keeps its own file, so the
/// areas are added to and described on their own.
/// </summary>
/// <param name="Name">How the area is introduced in the tool descriptions ("Social media").</param>
/// <param name="Words">What the area is, in a few words ("the company's posts on Facebook and Instagram").</param>
public sealed record ProtonTargetArea(
    string Name,
    string Words,
    IReadOnlyDictionary<ProtonPage, ProtonPageSpec> Pages,
    IReadOnlyDictionary<ProtonSurface, ProtonSurfaceSpec> Surfaces,
    IReadOnlyDictionary<ProtonRefType, ProtonRecordKind> Records);
