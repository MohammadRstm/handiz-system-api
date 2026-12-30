using System.Security.Claims;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Authorization.Handlers;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Auth.Abstraction;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>
/// People with the access the app itself works out for them, asked about through its own permission policies: no copy of
/// either, so what these tests find open is what the endpoints let through.
/// </summary>
internal static class ProtonTestPeople
{
    private static readonly IReadOnlyList<EffectivePermissions.Grant> Catalog =
        PermissionCatalog.Definitions.Select(d => new EffectivePermissions.Grant(d.Code, d.DomainCode)).ToList();

    /// <summary>Roles, businesses, service areas, and access changed by hand, each by the name a failing test shows.</summary>
    public static readonly IReadOnlyDictionary<string, UserAccess> All = new Dictionary<string, UserAccess>
    {
        ["super admin"] = Of(RoleCodes.SuperAdmin, null),
        ["design admin"] = Of(RoleCodes.Admin, DomainCodes.Design),
        ["execution admin"] = Of(RoleCodes.Admin, DomainCodes.Execution),
        ["designer"] = Of(RoleCodes.Employee, DomainCodes.Design),
        ["site staff"] = Of(RoleCodes.Employee, DomainCodes.Execution),
        ["website admin with Proton"] = Of(RoleCodes.Admin, DomainCodes.Website, give: [PermissionCodes.ProtonUse]),
        ["social admin"] = Of(RoleCodes.Admin, DomainCodes.Social),
        ["social admin who publishes"] = Of(RoleCodes.Admin, DomainCodes.Social, give: [PermissionCodes.SocialPublish]),
        ["talent admin with Proton"] = Of(RoleCodes.Admin, DomainCodes.Talent, give: [PermissionCodes.ProtonUse]),
        ["leads admin with Proton and search"] = Of(RoleCodes.Admin, DomainCodes.Leads, give: [PermissionCodes.ProtonUse, PermissionCodes.LeadSearchView]),
        ["designer who sees money"] = Of(RoleCodes.Employee, DomainCodes.Design, give: [PermissionCodes.FinancialView]),
        ["designer who sees everyone's work"] = Of(RoleCodes.Employee, DomainCodes.Design, give: [PermissionCodes.WorkEntryViewAll]),
        ["designer without projects"] = Of(RoleCodes.Employee, DomainCodes.Design, take: [PermissionCodes.ProjectView]),
        ["design admin without reports"] = Of(RoleCodes.Admin, DomainCodes.Design, take: [PermissionCodes.ReportView]),
        ["design admin who sees money"] = Of(RoleCodes.Admin, DomainCodes.Design, give: [PermissionCodes.FinancialView]),
        ["design admin without clients"] = Of(RoleCodes.Admin, DomainCodes.Design, take: [PermissionCodes.ClientView]),
        ["design admin who sees sites"] = Of(RoleCodes.Admin, DomainCodes.Design, give: [PermissionCodes.SiteLogViewAll]),
        ["design admin with salaries"] = Of(RoleCodes.Admin, DomainCodes.Design, give: [PermissionCodes.SalaryView]),
        ["admin with only Proton"] = Of(RoleCodes.Admin, DomainCodes.Design, take: PermissionCatalog.Definitions.Select(d => d.Code).Where(c => c != PermissionCodes.ProtonUse)),
    };

    public static UserAccess Of(string role, string? domain, IEnumerable<string>? give = null, IEnumerable<string>? take = null)
        => EffectivePermissions.Resolve(
            1, role, domain, Catalog, PermissionCatalog.Grants[role].Select(code => Catalog.Single(p => p.Code == code)),
            [.. (give ?? []).Select(c => new EffectivePermissions.Override(c, PermissionEffect.Grant)),
             .. (take ?? []).Select(c => new EffectivePermissions.Override(c, PermissionEffect.Revoke))]);

    public static ProtonToolContext Context(UserAccess access, params string[] hidden) => Context(access, hidden, []);

    /// <summary>In an app that doesn't show these businesses, nor what these permissions are for.</summary>
    public static ProtonToolContext Context(UserAccess access, string[] hiddenDomains, string[] hiddenPermissions)
    {
        var permissions = new Mock<IPermissionService>();
        permissions.Setup(p => p.GetAccessAsync(access.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(access);
        var services = new ServiceCollection().AddLogging();
        services.AddAuthorizationCore();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler>(new PermissionHandler(permissions.Object));
        services.AddSingleton<IAuthorizationHandler, PasswordChangeCompletedHandler>();
        var provider = services.BuildServiceProvider();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AuthClaimTypes.UserId, access.UserId.ToString())], "test"));
        return new ProtonToolContext(
            caller, access, provider.GetRequiredService<IAuthorizationService>(), provider, new DateOnly(2026, 12, 25), DayOfWeek.Monday,
            hiddenDomains, hiddenPermissions);
    }

    /// <summary>The tools they have and the ones their access leaves out, as a question opens them.</summary>
    public static async Task<(IReadOnlyList<IProtonTool> Open, IReadOnlyList<IProtonTool> Closed)> ToolsAsync(ProtonToolContext context)
    {
        var open = new List<IProtonTool>();
        foreach (var tool in ProtonTestTools.All)
        {
            if (context.Access.CanSee(tool.OnlyInDomain) && await context.CanCallAsync(tool.Endpoint))
            {
                open.Add(tool);
            }
        }

        return (open, context.Access.IsSuperAdmin ? [] : ProtonTestTools.All.Except(open)
            .Where(t => context.Shows(ID_Indetails.api.Proton.Agent.ProtonToolList.DomainOf(t)) && context.ShowsEndpoint(t.Endpoint)).ToList());
    }
}
