using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Repositories.Auth.Abstraction;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.FollowUps;

/// <summary>
/// Carries out one change at the time its owner confirmed it for. Nobody is watching, so it is held to more than a
/// confirmation is: it is claimed first (so it runs once, on one server), it must still be an everyday change with its
/// family switched on, its owner must still be active and use Proton, and their access must be exactly what it was
/// when the card was made; then it runs as them through the same tool, endpoint policies, validators and service as a
/// press on Confirm. Whatever happens, they are told. A scope runs one change: it takes that person's identity.
/// </summary>
public sealed class ProtonScheduledChangeRunner(
    IProtonActionRepository actions,
    IUserRepository users,
    IPermissionService permissions,
    ProtonToolbox toolbox,
    ProtonConversationStore conversations,
    INotificationSender notifications,
    IUnitOfWork unitOfWork,
    IHttpContextAccessor accessor,
    IServiceProvider services,
    IClock clock,
    IOptions<ProtonOptions> options,
    ILoggerFactory loggers)
{
    private readonly ILogger _log = loggers.CreateLogger(ProtonToolbox.LogCategory);

    /// <summary>The scheduled changes whose time has come, oldest first.</summary>
    public Task<IReadOnlyList<Guid>> DueAsync(CancellationToken cancellationToken)
        => options.Value.FollowUps.Enabled
            ? actions.DueScheduledAsync(clock.UtcNow, options.Value.FollowUps.BatchSize, cancellationToken)
            : Task.FromResult<IReadOnlyList<Guid>>([]);

    /// <summary>Runs one due change, unless it was cancelled or taken by another server first. True when it was taken here.</summary>
    public async Task<bool> RunAsync(Guid actionId)
    {
        var now = clock.UtcNow;
        var action = await actions.FindAsync(actionId, CancellationToken.None);
        if (action?.RunAt is not { } runAt || !await actions.TryClaimScheduledAsync(actionId, now, CancellationToken.None))
        {
            return false;
        }

        var settings = options.Value;
        if (ProtonScheduleRules.Missed(runAt, now, settings.FollowUps.ScheduleLimits))
        {
            await FailAsync(action, "missed", ErrorCodes.ProtonActionMissed,
                "Its time passed while Hourline was unavailable, so it wasn't done. Ask me again if you still want it.");
            return true;
        }

        if (ProtonCoverage.FamilyOf(action.Tool) is not { } family || !settings.Actions.IsOn(family) || !ProtonCoverage.MayRunWithoutCard(action.Tool))
        {
            await FailAsync(action, "failed", ErrorCodes.ProtonActionsOff, "This kind of change is switched off for Proton now, so it wasn't done. You can make it in the app.");
            return true;
        }

        var user = await users.GetByIdAsync(action.UserId, CancellationToken.None);
        var access = await permissions.GetAccessAsync(action.UserId, CancellationToken.None);
        var call = ProtonActionService.CallOf(action);
        if (user is not { Status: UserStatus.Active } || !access.Has(PermissionCodes.ProtonUse)
            || call is null || call.Fingerprint != ProtonToolbox.FingerprintOf(access))
        {
            await FailAsync(action, "failed", ErrorCodes.ProtonActionAccessChanged,
                "Your access changed since you scheduled this, so it wasn't done. Ask me again if you still want it.");
            return true;
        }

        var principal = StaffPrincipal.For(user);
        using var acting = StaffPrincipal.ActAs(accessor, principal, services);
        ProtonActionDone done;
        try
        {
            var session = await toolbox.OpenAsync(principal, user.Id, new ProtonOrigin(action.ConversationId, action.Model, action.PromptVersion), CancellationToken.None);
            done = await session.ExecuteAsync(action.Id, action.Tool, call.Args.GetRawText(), CancellationToken.None);
        }
        catch (Exception exception)
        {
            // whatever the service staged before it failed must not be saved with the notification below
            unitOfWork.DiscardChanges();
            var failure = ProtonActionService.FailureOf(exception);
            _log.Log(failure.MaybeSaved ? LogLevel.Error : LogLevel.Warning, exception,
                "Proton scheduled action {ActionId} ({Tool}) failed with {Code}.", actionId, action.Tool, failure.Code);
            await FailAsync(action, "failed", failure.Code, failure.MaybeSaved
                ? "Something went wrong while it was being made: it may or may not have been saved. Check before asking again."
                : $"It wasn't done, and nothing was changed: {failure.Message}");
            return true;
        }

        await actions.FinishAsync(actionId, ProtonActionStatus.Succeeded, done.ResultType, done.ResultId, null, null, clock.UtcNow, CancellationToken.None);
        _log.LogInformation("Proton scheduled action {ActionId} ({Tool}) ran on {ResultType} {ResultId}.", actionId, action.Tool, done.ResultType, done.ResultId);
        await TellAsync(action, "done", done.Message,
            $"The change the user scheduled, \"{ProtonActionService.Title(action)}\", was carried out at its time: {done.Message}");
        return true;
    }

    private async Task FailAsync(ProtonAction action, string status, string code, string message)
    {
        await actions.FinishAsync(action.PublicId, ProtonActionStatus.Failed, null, null, code, ProtonActionService.Short(message), clock.UtcNow, CancellationToken.None);
        if (status == "missed" || code is ErrorCodes.ProtonActionsOff or ErrorCodes.ProtonActionAccessChanged)
        {
            _log.LogWarning("Proton scheduled action {ActionId} ({Tool}) was not run: {Code}.", action.PublicId, action.Tool, code);
        }

        await TellAsync(action, status, message, $"The change the user scheduled, \"{ProtonActionService.Title(action)}\", was not carried out at its time. {message}");
    }

    /// <summary>The owner is told in the app, and so is their conversation if it is still open, so Proton doesn't say it is still waiting.</summary>
    private async Task TellAsync(ProtonAction action, string status, string message, string note)
    {
        var conversation = conversations.Find(action.UserId, action.ConversationId);
        conversation?.NoteAction(note);
        conversation?.Decided(action.PublicId);
        try
        {
            await notifications.SendAsync(
                new NotificationDraft(
                    NotificationKinds.ProtonScheduledChange, null, null, null, "proton_action", action.Id,
                    new { title = ProtonActionService.Title(action), status, message = ProtonActionService.Short(message) }),
                [action.UserId], CancellationToken.None);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            // the change's outcome is recorded either way; only the telling failed
            unitOfWork.DiscardChanges();
            _log.LogError(exception, "Telling the user about Proton scheduled action {ActionId} failed.", action.PublicId);
        }
    }
}
