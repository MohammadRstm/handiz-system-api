using System.Security.Claims;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Prompts;
using ID_Indetails.api.Proton.Safety;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Services.Auth.Abstraction;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Analysis;

/// <summary>
/// What Proton mentions when the panel opens: the few things most worth a look, from the same rules and the same
/// read-only, permission-checked path as get_attention, without a model call, so it costs nothing and uses no question.
/// It scans every project, so it is kept a few minutes for its person and the permissions they had: opening the panel
/// again doesn't scan again, and any change to their permissions makes a new one at once.
/// </summary>
public sealed class ProtonBriefingService(
    ProtonToolbox toolbox,
    ProtonAnalysisService analysis,
    ProtonUsageService usage,
    IPermissionService permissions,
    IMemoryCache cache,
    IOptions<ProtonOptions> options)
{
    private const int Items = 3;
    public static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(3);

    public async Task<ProtonBriefingResponse> BriefAsync(ClaimsPrincipal caller, long userId, CancellationToken cancellationToken)
    {
        if (!usage.IsSwitchedOn)
        {
            throw new ServiceUnavailableException(ErrorCodes.ProtonUnavailable, "Proton isn't switched on.");
        }

        var groups = await GroupsAsync(caller, userId, cancellationToken);
        return new ProtonBriefingResponse(
            groups.Take(Items).Select(g => new ProtonBriefingItem(
                    g.ProjectId is { } id ? new ProtonRef(ProtonRefType.Project, id, g.ProjectName ?? "", g.Domain) : null,
                    g.Domain,
                    g.Signals.Select(s => s.Fact).ToList()))
                .ToList(),
            Math.Max(0, groups.Count - Items));
    }

    /// <summary>
    /// Everything the attention rules find for the person, one entry a project, most pressing first: what the briefing
    /// shows the top of, and what Proton's offers are decided from. Kept as the briefing is.
    /// </summary>
    public async Task<IReadOnlyList<ProtonSignalGroup>> GroupsAsync(ClaimsPrincipal caller, long userId, CancellationToken cancellationToken)
    {
        var access = await permissions.GetAccessAsync(userId, cancellationToken);
        var key = $"proton:briefing:{userId}:{string.Join(',', access.Permissions)}:{string.Join(',', access.VisibleDomains)}";
        if (cache.TryGetValue(key, out IReadOnlyList<ProtonSignalGroup>? kept) && kept is not null)
        {
            return kept;
        }

        var groups = await ScanAsync(caller, userId, cancellationToken);
        cache.Set(key, groups, KeepFor);
        return groups;
    }

    private async Task<IReadOnlyList<ProtonSignalGroup>> ScanAsync(ClaimsPrincipal caller, long userId, CancellationToken cancellationToken)
    {
        var tools = await toolbox.OpenAsync(caller, userId, new ProtonOrigin(Guid.Empty, options.Value.Model, ProtonPrompts.ChatVersion), cancellationToken);
        // exactly when the user could ask for it: the briefing is get_attention's answer, read the same way
        if (!tools.Tools.Any(t => t is GetAttentionTool))
        {
            return [];
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.ToolTimeoutSeconds));
        var scan = await ProtonReadOnly.RunAsync(() => analysis.SignalsAsync(tools.Context, null, timeout.Token));
        // nothing about a business this app doesn't show: it couldn't be opened from here
        return ProtonSignals.Rank(scan.Signals, int.MaxValue).Groups
            .Where(g => g.Domain is null || !options.Value.HiddenDomains.Contains(g.Domain)).ToList();
    }
}
