using System.ComponentModel;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Payroll;
using ID_Indetails.api.DTO.Response.Permissions;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Agent;
using ID_Indetails.api.Proton.Memory;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Payroll.Abstraction;
using ID_Indetails.api.Services.Permissions.Abstraction;
using ID_Indetails.api.Services.Push.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record PermissionsQuery
{
    [Description("Someone (from find): what they hold, what was given or taken away by hand, and what their role gives.")]
    public long? UserId { get; init; }

    [Description("Words in a permission's name or code, to find the one meant.")]
    public string? Search { get; init; }
}

public sealed record PermissionRow(string Code, string Description, string? Business, IReadOnlyList<string> RoleDefaults);

/// <param name="HeldByHand">Given on top of their role.</param>
/// <param name="TakenAway">Their role gives them, but they don't hold them.</param>
public sealed record PersonPermissionsCard(
    string Role, string? Business, bool IsJoker, IReadOnlyList<string> Holds, IReadOnlyList<string> HeldByHand, IReadOnlyList<string> TakenAway);

public sealed record PermissionsResult(IReadOnlyList<PermissionRow> Permissions, PersonPermissionsCard? Person);

/// <summary>Every permission with what it allows and who holds it by default, and what one person holds: as the permission screens return them.</summary>
public sealed class GetPermissionsTool(IPermissionManagementService permissions) : ProtonReadTool<PermissionsQuery>
{
    public override string Name => "get_permissions";

    public override string Description =>
        "The permission codes, with what each allows and which roles hold it by default (search by words), and for one " +
        "person (user_id) what they hold now, what was given on top of their role and what was taken away. Gives the " +
        "codes propose_permissions needs.";

    // the catalog and a person's permissions share one policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<PermissionsController>(nameof(PermissionsController.GetCatalog));

    protected override ProtonShown ShownOf(PermissionsQuery input, ProtonToolOutput output, ProtonToolContext context)
        => input.UserId is { } person
            ? ProtonShown.Near("their page opens the permissions window", ProtonResultPlace.Of(ProtonRefType.Person, person))
            : ProtonShown.Nowhere("the app lists permissions for one person at a time");

    protected override async Task<ProtonToolOutput> RunAsync(PermissionsQuery input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var words = (input.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rows = (await permissions.GetCatalogAsync(cancellationToken))
            .Where(p => context.ShowsPermission(p.Code))
            .Where(p => words.All(w => p.Code.Contains(w, StringComparison.OrdinalIgnoreCase) || p.Description.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Select(p => new PermissionRow(p.Code, p.Description, p.Domain, p.DefaultFor))
            .ToList();

        PersonPermissionsCard? person = null;
        if (input.UserId is { } userId)
        {
            var held = await permissions.GetForUserAsync(userId, cancellationToken);
            person = new PersonPermissionsCard(
                held.Role, held.Domain, held.IsJoker, held.Permissions.Where(context.ShowsPermission).ToList(),
                held.Overrides.Where(o => o.Effect == PermissionEffect.Grant).Select(o => o.Code).Where(context.ShowsPermission).ToList(),
                held.Overrides.Where(o => o.Effect == PermissionEffect.Revoke).Select(o => o.Code).Where(context.ShowsPermission).ToList());
        }

        return ProtonToolOutput.Of(new PermissionsResult(rows, person));
    }
}

public sealed record MyPermissionsQuery
{
    [Description("Words for one thing (\"salaries\", \"void an invoice\"): whether they hold what is about it. Leave out for all they hold, in one call.")]
    public string? Query { get; init; }
}

/// <param name="Allows">What the permission lets its holder do or see.</param>
/// <param name="Business">The one business or area it is limited to.</param>
/// <param name="EmployeesOnly">Only an employee can have it: no admin holds it, whoever asks for it.</param>
public sealed record MyPermissionRow(string Allows, string Explained, bool Held, string? Business, bool? EmployeesOnly);

/// <param name="Holds">What they hold: only without words to look for.</param>
/// <param name="HoldsEverything">A super admin's, in place of the list.</param>
/// <param name="GivenByHand">Of what they hold, given on top of their role.</param>
/// <param name="TakenAway">Their role gives them, but they don't hold them.</param>
public sealed record MyPermissionsResult(
    string Role,
    IReadOnlyList<string> Sees,
    string? HoldsEverything = null,
    IReadOnlyList<string>? Holds = null,
    IReadOnlyList<string>? GivenByHand = null,
    IReadOnlyList<string>? TakenAway = null,
    IReadOnlyList<MyPermissionRow>? Matches = null,
    string? Note = null);

/// <summary>
/// What the person asking holds themselves, as their own My access page lists it: never anyone else's, and it changes
/// nothing. With words it also says what the app has that they don't hold, so a closed thing isn't called missing.
/// </summary>
public sealed class GetMyPermissionsTool(IPermissionManagementService permissions) : ProtonReadTool<MyPermissionsQuery>
{
    private const int MaxMatches = 8;

    public override string Name => "get_my_permissions";

    public override string Description =>
        "What this user's own access includes: their role, the businesses and areas they see, and the permissions they hold. " +
        "With query, whether they hold what is about it, so you can tell something closed to them from something the app doesn't have. " +
        "Only the user's own, read as it is now; someone else's is another tool, for those who manage permissions.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<ProfileController>(nameof(ProfileController.Permissions));

    protected override ProtonShown ShownOf(MyPermissionsQuery input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnSurface(ProtonSurface.MyAccess));

    protected override async Task<ProtonToolOutput> RunAsync(MyPermissionsQuery input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var access = context.Access;
        var mine = new MyPermissionsResult(access.Role, access.VisibleDomains.Where(context.Shows).Select(ProtonCompanyFactsService.AreaName).ToList());
        if (input.Query?.Trim() is { Length: > 0 } query)
        {
            var matches = Matching(query, context);
            return ProtonToolOutput.Of(mine with
            {
                Matches = matches,
                Note = matches.Count == 0 ? "No permission is about these words. Try others, or go through your tools: what neither has, the app may not have." : null,
            });
        }

        if (access.IsSuperAdmin)
        {
            return ProtonToolOutput.Of(mine with
            {
                HoldsEverything = "Every permission there is, except what only employees have: logging hours, their own work entries, asking for time off.",
            });
        }

        var held = (await permissions.GetMineAsync(cancellationToken)).Where(p => context.Shows(DomainOf(p.Code)) && context.ShowsPermission(p.Code)).ToLookup(p => p.Source, p => p.Description);
        return ProtonToolOutput.Of(mine with
        {
            Holds = [.. held[PermissionSource.Role], .. held[PermissionSource.Granted]],
            GivenByHand = held[PermissionSource.Granted].ToList() is { Count: > 0 } given ? given : null,
            TakenAway = held[PermissionSource.Removed].ToList() is { Count: > 0 } taken ? taken : null,
        });
    }

    /// <summary>The permissions with the most of these words in them, held or not; one for something this app doesn't show is left out.</summary>
    private static List<MyPermissionRow> Matching(string query, ProtonToolContext context)
    {
        var words = ProtonToolIndex.Words(query).ToHashSet();
        var scored = PermissionCatalog.Definitions
            .Where(d => context.Shows(d.DomainCode) && context.ShowsPermission(d.Code))
            .Select(d => (Definition: d, Score: Score(d)))
            .Where(d => d.Score > 0)
            .OrderByDescending(d => d.Score)
            .ToList();
        return scored.TakeWhile(d => d.Score == scored[0].Score).Take(MaxMatches).Select(d => new MyPermissionRow(
            d.Definition.Description,
            PermissionExplanations.Of(d.Definition.Code),
            context.Access.Has(d.Definition.Code),
            d.Definition.DomainCode is { } domain ? ProtonCompanyFactsService.AreaName(domain) : null,
            PermissionCatalog.OwnWork.Contains(d.Definition.Code) ? true : null)).ToList();

        // a word in its name or code says more than one in its explanation
        int Score(PermissionCatalog.Definition definition)
        {
            var named = ProtonToolIndex.Words($"{definition.Code} {definition.Description}").ToHashSet();
            var explained = ProtonToolIndex.Words(PermissionExplanations.Of(definition.Code)).ToHashSet();
            return words.Sum(w => named.Contains(w) ? 2 : explained.Contains(w) ? 1 : 0);
        }
    }

    private static string? DomainOf(string code) => PermissionCatalog.Definitions.FirstOrDefault(d => d.Code == code)?.DomainCode;
}

public sealed record HourExcusesQuery
{
    [Description("From find.")]
    public required long UserId { get; init; }

    [Description("The month, YYYY-MM. Default this month.")]
    public string? Month { get; init; }
}

public sealed record HourExcuseRow(long Id, DateOnly Month, ExcuseKind Kind, int? Minutes, IReadOnlyList<DateOnly> Days, bool IsPaid, string? Note);

/// <summary>The hours excused in someone's month, as the salary detail lists them (without what anything is worth).</summary>
public sealed class ListHourExcusesTool(ISalaryService salaries) : ProtonReadTool<HourExcusesQuery>
{
    public override string Name => "list_hour_excuses";

    public override string Description =>
        "The hours excused in someone's month (minutes or days, paid or not, with the note): the ids propose_hour_excuse " +
        "needs to remove one. Never what anything is worth.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SalariesController>(nameof(SalariesController.Get));

    protected override ProtonShown ShownOf(HourExcusesQuery input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Near(
            "their row in the month's pay opens the hours excused",
            DateOnly.TryParseExact($"{input.Month?.Trim()}-01", "yyyy-MM-dd", out var month)
                ? ProtonResultPlace.ForMonth(ProtonPage.Salaries, month.Year, month.Month, ProtonPageTab.Monthly, ProtonSpot.SalariesEmployees)
                : ProtonResultPlace.OnPage(ProtonPage.Salaries, tab: ProtonPageTab.Monthly, spot: ProtonSpot.SalariesEmployees));

    protected override async Task<ProtonToolOutput> RunAsync(HourExcusesQuery input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new SalaryMonthQuery { Month = input.Month?.Trim() };
        await context.ValidateAsync(query, cancellationToken);
        var detail = await salaries.GetAsync(input.UserId, query, cancellationToken);
        return ProtonToolOutput.Of(detail.Excuses
            .Select(e => new HourExcuseRow(e.Id, e.Month, e.Kind, e.Minutes, e.Days, e.IsPaid, ProtonText.Cut(e.Note, 200)))
            .ToList());
    }
}

public sealed record DeviceRow(long Id, DevicePlatform Platform, string? AppVersion, DateTime AddedAt, DateTime LastSeenAt);

/// <summary>The user's own phones that receive pushes, as GET /api/me/devices returns them (never a push token).</summary>
public sealed class ListMyDevicesTool(IDeviceService devices) : ProtonReadTool<NoSettingsInput>
{
    public override string Name => "list_my_devices";

    public override string Description =>
        "The user's own phones that get pushes (platform, app version, when added): the ids propose_remove_device needs.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<DevicesController>(nameof(DevicesController.List));

    protected override ProtonShown ShownOf(NoSettingsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Nowhere("only the phone app has them");

    protected override async Task<ProtonToolOutput> RunAsync(NoSettingsInput input, ProtonToolContext context, CancellationToken cancellationToken)
        => ProtonToolOutput.Of((await devices.ListAsync(cancellationToken))
            .Select(d => new DeviceRow(d.Id, d.Platform, d.AppVersion, d.CreatedAt, d.UpdatedAt))
            .ToList());
}

/// <param name="QuietFrom">HH:mm in company time; null with <paramref name="QuietTo"/> when there are no quiet hours.</param>
/// <param name="MutedCategories">No pushes at all for these.</param>
public sealed record NotificationSettingsCard(string? QuietFrom, string? QuietTo, IReadOnlyList<NotificationCategory> MutedCategories, bool IsDefault);

/// <summary>The user's own quiet hours and muted push categories, as GET /api/me/notification-settings returns them.</summary>
public sealed class GetMyNotificationSettingsTool(INotificationSettingsService settings) : ProtonReadTool<NoSettingsInput>
{
    public override string Name => "get_my_notification_settings";

    public override string Description => "The user's own notification settings on their phone: their quiet hours, when nothing is pushed at night (company time), and the categories they muted. propose_notification_settings changes them.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationSettingsController>(nameof(NotificationSettingsController.Get));

    protected override ProtonShown ShownOf(NoSettingsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Nowhere("they are set in the phone app");

    protected override async Task<ProtonToolOutput> RunAsync(NoSettingsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var s = await settings.GetAsync(cancellationToken);
        return ProtonToolOutput.Of(new NotificationSettingsCard(Time(s.QuietFromMinute), Time(s.QuietToMinute), s.MutedCategories, s.IsDefault));
    }

    public static string? Time(int? minute) => minute is { } m ? $"{m / 60:00}:{m % 60:00}" : null;
}
