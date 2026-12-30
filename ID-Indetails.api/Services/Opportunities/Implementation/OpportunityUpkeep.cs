using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Repositories.Opportunities.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Opportunities.Abstraction;

namespace ID_Indetails.api.Services.Opportunities.Implementation;

public sealed class OpportunityUpkeep(IOpportunityRepository opportunities, INotificationSender sender, IClock clock) : IOpportunityUpkeep
{
    public async Task RemindAsync(CancellationToken cancellationToken = default)
    {
        if (OpportunityRules.DayToRemind(clock.ToCompanyTime(clock.UtcNow)) is not { } today)
        {
            return;
        }

        var due = await opportunities.StepsOnAsync(today, cancellationToken);
        if (due.Count == 0)
        {
            return;
        }

        // an owner who can no longer open the board isn't told what is on it
        var readers = (await sender.HoldersAsync(DomainCodes.Leads, PermissionCodes.OpportunityView, cancellationToken)).ToHashSet();
        foreach (var opportunity in due.Where(o => readers.Contains(o.OwnerId)))
        {
            await sender.SendOnceAsync(
                new NotificationDraft(NotificationKinds.OpportunityStepDue, null, DomainCodes.Leads, null, "opportunity", opportunity.Id,
                    new { name = opportunity.Name, organisation = opportunity.Organisation, step = opportunity.NextStep }),
                OpportunityRules.ReminderKey(opportunity.Id, today),
                [opportunity.OwnerId],
                cancellationToken);
        }
    }

    public Task<int> DeleteOldContactsAsync(CancellationToken cancellationToken = default)
        => opportunities.DeleteContactsLostBeforeAsync(OpportunityRules.DeleteContactsLostBefore(clock.UtcNow), cancellationToken);
}
