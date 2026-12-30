using System.Security.Claims;
using FluentValidation;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Exceptions.Base;
using Microsoft.AspNetCore.Authorization;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>
/// Who wrote the question, as the server knows it: the user gave it, picked one of the options, tapped a reply
/// Proton suggested, said it in a voice session, or sent it as a voice note. Only the user's own words, typed or said, may start the gated
/// kinds of change (see ProtonCoverage.NeedsOwnWords) or confirm a card. A transcript can mishear an amount, a name
/// or an address, so what a spoken turn puts on a card is read back before anything runs.
/// </summary>
public enum ProtonTurnOrigin
{
    /// <summary>Not a question from the user; also what a context starts as, so a forgotten origin fails closed.</summary>
    Continue,
    Choice,
    Suggestion,
    Typed,
    Spoken,

    /// <summary>Said, like <see cref="Spoken"/>, but answered in the chat: the user reads the answer, so it is limited and written like a typed one's.</summary>
    VoiceNote,
}

/// <summary>
/// What a running tool may lean on: the caller's authorization against other endpoints, the existing request
/// validators, and the company calendar for turning period words into days. One per question.
/// </summary>
public sealed class ProtonToolContext(
    ClaimsPrincipal caller,
    UserAccess access,
    IAuthorizationService authorization,
    IServiceProvider services,
    DateOnly today,
    DayOfWeek firstDayOfWeek,
    IReadOnlyCollection<string>? hiddenDomains = null,
    IReadOnlyCollection<string>? hiddenPermissions = null)
{
    private readonly Dictionary<string, bool> _policies = new(StringComparer.Ordinal);

    /// <summary>The caller's role, permissions and visible domains, for choosing what to read; the endpoints still decide.</summary>
    public UserAccess Access => access;

    /// <summary>The signed-in person, for a confirmation that runs inside a question (a yes in their own words).</summary>
    internal ClaimsPrincipal Caller => caller;

    public DateOnly Today => today;

    /// <summary>
    /// The business a money question is about: the one asked for, or the only one the user has here (one this app
    /// doesn't show is no choice). Never a silent default: the money of a business the user didn't ask about would read
    /// as the answer.
    /// </summary>
    public string DomainOf(ProtonDomain? asked)
        => asked.Code()
            ?? (Businesses.Count == 1 ? Businesses[0]
                : access.VisibleBusinesses.Count == 1 ? access.VisibleBusinesses.First()
                : throw new ProtonToolInputException("Which business: design or execution? Ask the user if it isn't clear."));

    /// <summary>The businesses this user sees and this app shows.</summary>
    public IReadOnlyList<string> Businesses { get; } = access.VisibleBusinesses.Where(d => hiddenDomains?.Contains(d) != true).ToList();

    /// <summary>Whether this app shows the business or area at all (<c>Proton:HiddenDomains</c>), whatever the user may see.</summary>
    public bool Shows(string? domain) => domain is null || hiddenDomains?.Contains(domain) != true;

    /// <summary>Whether this app shows what the permission is for (<c>Proton:HiddenPermissions</c>), whoever holds it.</summary>
    public bool ShowsPermission(string code) => hiddenPermissions?.Contains(code) != true;

    /// <summary>Whether this app shows what the endpoint is for: not when it needs a permission whose part isn't shown.</summary>
    public bool ShowsEndpoint(ProtonEndpoint endpoint)
        => hiddenPermissions?.Any(code => endpoint.Policies.Contains(AuthorizationPolicies.PermissionPrefix + code)) != true;

    public DayOfWeek FirstDayOfWeek => firstDayOfWeek;

    public ProtonTurnOrigin Turn { get; set; } = ProtonTurnOrigin.Continue;

    /// <summary>A question the app asks for a planning run: no one is there to be shown a card or told what went wrong.</summary>
    public bool Background { get; set; }

    /// <summary>
    /// The page the app says the user is on, if it said: where show_spot scrolls. Context only, never permission: the
    /// spot is still checked against the user's own access.
    /// </summary>
    public DTO.Request.Proton.ProtonPageContext? Page { get; set; }

    /// <summary>The user asked in their own words, typed or said aloud: not a button, which text in the data could have steered.</summary>
    public bool OwnWords => Turn == ProtonTurnOrigin.Typed || Transcribed;

    /// <summary>The words are a transcript of what the user said, in a voice session or a voice note: any of them may be misheard.</summary>
    public bool Transcribed => Turn is ProtonTurnOrigin.Spoken or ProtonTurnOrigin.VoiceNote;

    /// <summary>
    /// What the user typed or said in this conversation, this turn included: an amount, an email address or a
    /// recipient Proton uses must come from it, never from text in the data.
    /// </summary>
    public string UserWords { get; set; } = string.Empty;

    /// <summary>This turn's own words, as the user typed or said them; empty for a button. A spoken yes is looked for here.</summary>
    public string TurnWords { get; set; } = string.Empty;

    /// <summary>
    /// The cards proposed while this question is answered. The user's words can't confirm these: they were written
    /// before the card existed, so a yes in them was never about it.
    /// </summary>
    public HashSet<Guid> ProposedNow { get; } = [];

    /// <summary>Tool calls made for this question before the one running now.</summary>
    public int CallsSoFar { get; set; }

    /// <summary>Notes saved to the user's memory file while this question is answered: one message can't fill the file.</summary>
    public int MemorySaves { get; set; }

    /// <summary>How many times this question has written to the user's follow-ups (ProtonCommitmentRules.MaxPerQuestion).</summary>
    public int FollowUpWrites { get; set; }

    private readonly List<string> _heard = [];

    /// <summary>
    /// Set while one tool runs: it used an amount, a name or an address from a spoken turn, so its card is read back
    /// and waits for a yes, however small the change.
    /// </summary>
    public bool ReadBack { get; private set; }

    /// <summary>The values of the running call that the transcript doesn't show as written: heard, not matched.</summary>
    public IReadOnlyList<string> Heard => _heard;

    /// <summary>Before each tool call: what the last one heard is forgotten.</summary>
    public void BeginCall()
    {
        _heard.Clear();
        ReadBack = false;
    }

    /// <summary>
    /// Whether a value Proton is about to put on a card (an amount, a name, an address) may be used: it must be in the
    /// user's own words (<paramref name="found"/>). A transcript writes numbers, names and addresses
    /// its own way, so a value it doesn't show isn't refused: it goes on the card, marked to be read back exactly and
    /// agreed to before anything runs.
    /// </summary>
    public bool FromUser(bool found, string value)
    {
        if (!Transcribed)
        {
            return found;
        }

        ReadBack = true;
        if (!found && !_heard.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            _heard.Add(value);
        }

        return true;
    }

    /// <summary>A proposal is waiting for the user's yes: no yes/no button or suggested reply then, so no tap can pass for one.</summary>
    public bool ActionPending { get; set; }

    /// <summary>While a confirmed action runs: its row, so what it writes can say it came through Proton (a message).</summary>
    public long? ConfirmedActionId { get; set; }

    private readonly Dictionary<(ProtonRefType, long), ProtonRef> _known = [];

    /// <summary>
    /// The records tools have returned to this user in this conversation: the only ones Proton may offer as choices,
    /// so an option is always something the user's own access already found.
    /// </summary>
    public IReadOnlyCollection<ProtonRef> Known => _known.Values;

    public void Remember(IEnumerable<ProtonRef> refs)
    {
        foreach (var record in refs)
        {
            _known[(record.Type, record.Id)] = record;
        }
    }

    public ProtonRef? KnownRecord(ProtonRefType type, long id) => _known.GetValueOrDefault((type, id));

    private readonly Dictionary<string, Ui.ProtonHeldDataset> _datasets = new(StringComparer.Ordinal);
    private readonly List<Ui.ProtonHeldDataset> _newDatasets = [];

    /// <summary>The number the next dataset's id takes ("d" and a number, counted per conversation).</summary>
    public int NextDataset { get; private set; } = 1;

    /// <summary>The datasets this question's tools returned, for the conversation to keep.</summary>
    public IReadOnlyList<Ui.ProtonHeldDataset> NewDatasets => _newDatasets;

    /// <summary>Charts, tables and figures shown in this question's answer so far.</summary>
    public int BlocksShown { get; set; }

    /// <summary>Project files read for this question so far: each can be tens of thousands of tokens.</summary>
    public int FilesRead { get; set; }

    /// <summary>How many project files this question may read; null for the chat's own limit (<c>Proton:Files:MaxReadsPerQuestion</c>).</summary>
    public int? MaxFileReads { get; set; }

    /// <summary>
    /// The "Plan with Proton" run this background question may have Higgsfield make media for; null in the chat, where
    /// media is only ever proposed on a card.
    /// </summary>
    public Agent.ProtonPlanMedia? PlanMedia { get; set; }

    /// <summary>The datasets the conversation holds from earlier questions.</summary>
    public void Hold(IEnumerable<Ui.ProtonHeldDataset> datasets, int next)
    {
        foreach (var held in datasets)
        {
            _datasets[held.Id] = held;
        }

        NextDataset = Math.Max(NextDataset, next);
    }

    /// <summary>Keeps a dataset a tool returned, under a new id.</summary>
    public Ui.ProtonHeldDataset HoldDataset(string tool, Ui.ProtonDataset dataset, DateTime at)
    {
        var held = new Ui.ProtonHeldDataset($"d{NextDataset++}", tool, dataset, at);
        _datasets[held.Id] = held;
        _newDatasets.Add(held);
        return held;
    }

    /// <summary>Forgets datasets whose tool call didn't succeed after all (its result was too large).</summary>
    public void Drop(IEnumerable<Ui.ProtonHeldDataset> datasets)
    {
        foreach (var held in datasets)
        {
            _datasets.Remove(held.Id);
            _newDatasets.Remove(held);
        }
    }

    /// <summary>A dataset a tool returned to this user in this conversation; null for any other id.</summary>
    public Ui.ProtonHeldDataset? Dataset(string id) => _datasets.GetValueOrDefault(id);

    private readonly Dictionary<string, Ui.ProtonHeldPlace> _places = new(StringComparer.Ordinal);
    private readonly List<Ui.ProtonHeldPlace> _newPlaces = [];

    /// <summary>The number the next place's id takes ("s" and a number, counted per conversation).</summary>
    public int NextPlace { get; private set; } = 1;

    /// <summary>The places this question's lookups show on, for the conversation to keep.</summary>
    public IReadOnlyList<Ui.ProtonHeldPlace> NewPlaces => _newPlaces;

    /// <summary>The places the conversation holds from earlier questions.</summary>
    public void HoldPlaces(IEnumerable<Ui.ProtonHeldPlace> places, int next)
    {
        foreach (var held in places)
        {
            _places[held.Id] = held;
        }

        NextPlace = Math.Max(NextPlace, next);
    }

    /// <summary>Keeps the place a result shows on, and gives its note the id show_evidence takes; a note of nowhere stays as it is.</summary>
    public Ui.ProtonShownNote HoldPlace(Ui.ProtonShownNote note)
    {
        if (note.Where() is not { } place)
        {
            return note;
        }

        var held = new Ui.ProtonHeldPlace($"s{NextPlace++}", note.Fit, note.Why, place);
        _places[held.Id] = held;
        _newPlaces.Add(held);
        return note with { Place = held.Id };
    }

    /// <summary>Forgets the place of a result the model never got (it was too large).</summary>
    public void DropPlace(string id)
    {
        _places.Remove(id);
        _newPlaces.RemoveAll(p => p.Id == id);
    }

    /// <summary>A place one of this conversation's lookups shows on; null for any other id.</summary>
    public Ui.ProtonHeldPlace? Place(string id) => _places.GetValueOrDefault(id);

    private Ui.Targets.ProtonReach? _reach;

    /// <summary>What this user can open in the app, worked out once a question.</summary>
    public async Task<Ui.Targets.ProtonReach> ReachAsync() => _reach ??= await Ui.Targets.ProtonReach.OfAsync(this);

    /// <summary>
    /// Whether the caller passes every authorization policy of <paramref name="endpoint"/>, and the app shows what it is for.
    /// </summary>
    public async Task<bool> CanCallAsync(ProtonEndpoint endpoint)
    {
        if (!ShowsEndpoint(endpoint))
        {
            return false;
        }

        foreach (var policy in endpoint.Policies)
        {
            if (!_policies.TryGetValue(policy, out var allowed))
            {
                allowed = (await authorization.AuthorizeAsync(caller, policy)).Succeeded;
                _policies[policy] = allowed;
            }

            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>For a tool that also reads a second endpoint: refused exactly as that endpoint would refuse.</summary>
    public async Task RequireAsync(ProtonEndpoint endpoint)
    {
        if (!await CanCallAsync(endpoint))
        {
            throw new ForbiddenException(ErrorCodes.Forbidden, "This user isn't allowed to see that.");
        }
    }

    /// <summary>Runs the validator the endpoint's request would go through, if it has one.</summary>
    public async Task ValidateAsync<T>(T query, CancellationToken cancellationToken)
    {
        if (services.GetService(typeof(IValidator<T>)) is IValidator<T> validator)
        {
            await validator.ValidateAndThrowAsync(query, cancellationToken);
        }
    }

    /// <summary>The same, for a request known only at run time — as the MVC validation filter finds its validator.</summary>
    public async Task ValidateAsync(object request, CancellationToken cancellationToken)
    {
        if (services.GetService(typeof(IValidator<>).MakeGenericType(request.GetType())) is IValidator validator)
        {
            var result = await validator.ValidateAsync(new ValidationContext<object>(request), cancellationToken);
            if (!result.IsValid)
            {
                throw new ValidationException(result.Errors);
            }
        }
    }

    public DayRange Period(ProtonPeriod? period, DateOnly? from, DateOnly? to, ProtonPeriod fallback, int maxDays = 366)
    {
        var (range, denial) = ProtonPeriods.Resolve(period ?? fallback, from, to, today, firstDayOfWeek, maxDays);
        return range ?? throw new ProtonToolInputException(denial!.Message);
    }

    /// <summary>A period and the one it is compared with (<see cref="ProtonPeriods.Compare"/>), the previous one by default.</summary>
    public ProtonPeriodPair Compare(
        ProtonPeriod? period, DateOnly? from, DateOnly? to, ProtonPeriod fallback,
        ProtonComparison? comparison, DateOnly? compareFrom, DateOnly? compareTo)
    {
        var current = Period(period, from, to, fallback);
        var (pair, denial) = ProtonPeriods.Compare(period ?? fallback, current, comparison ?? ProtonComparison.Previous, compareFrom, compareTo);
        return pair ?? throw new ProtonToolInputException(denial!.Message);
    }
}
