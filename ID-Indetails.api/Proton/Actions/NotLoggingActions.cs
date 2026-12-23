using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Reports.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="UserId">One person to remind; null for everyone on the list.</param>
/// <param name="Reminded">Who the card said would be reminded: if that changed since, the reminder is refused.</param>
public sealed record LoggingReminderArgs(long? UserId, IReadOnlyList<long> Reminded);

public sealed record LoggingReminderInput : ProtonActionInput
{
    [Description("The one person to remind, from get_not_logging. Leave out to remind everyone on the list who wasn't reminded today.")]
    public long? UserId { get; init; }
}

/// <summary>
/// Asks Design employees who logged no work this week to log their hours, through POST
/// /api/reports/not-logging/{userId}/reminder or /reminders once confirmed: a notification, at most one a day per person
/// from anyone. The card names who will be reminded.
/// </summary>
public sealed class ProposeLoggingReminderTool(INotLoggingService notLogging) : ProtonActionTool<LoggingReminderInput, LoggingReminderArgs>
{
    public override string Name => "propose_logging_reminder";

    public override string Description =>
        "Propose asking Design employees who have logged no work this week to log their hours: one person, or everyone " +
        "on the list who wasn't reminded today (one reminder a day per person, from anyone). It sends them a " +
        "notification once the user confirms; the card names who will be reminded.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // reminding one person and reminding everyone share their policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ReportsController>(nameof(ReportsController.RemindAll));

    protected override async Task<(LoggingReminderArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        LoggingReminderInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var list = await notLogging.ListAsync(cancellationToken);
        if (input.UserId is { } userId)
        {
            var person = list.People.FirstOrDefault(p => p.Id == userId)
                         ?? throw new ProtonToolInputException("They aren't on this week's not-logging list: get_not_logging has who is.");
            if (person.RemindedToday)
            {
                throw new ProtonToolInputException($"{person.Name} was already reminded today: one reminder a day, from anyone.");
            }

            return (new LoggingReminderArgs(person.Id, [person.Id]),
                new ProtonPreview($"Remind {person.Name} to log their hours",
                    [new ProtonChange("Reminded", null, person.Name)],
                    "They get a notification asking them to log this week's hours. Nobody can remind them again today.",
                    Confirm: ProtonConfirm.Typed, Phrase: person.Name, Area: DomainCodes.Design,
                    Reach: $"Sends one notification to {person.Name}."),
                new ProtonRef(ProtonRefType.Person, person.Id, person.Name, DomainCodes.Design));
        }

        var fresh = list.People.Where(p => !p.RemindedToday).ToList();
        if (fresh.Count == 0)
        {
            throw new ProtonToolInputException(list.People.Count == 0
                ? "Everyone has logged work this week: there is nobody to remind."
                : "Everyone on the list was already reminded today.");
        }

        var changes = new List<ProtonChange> { new("Reminded", null, LoggingReminderText.Names(fresh)) };
        var skipped = list.People.Count - fresh.Count;
        if (skipped > 0)
        {
            changes.Add(new ProtonChange("Already reminded today", null, LoggingReminderText.Names(list.People.Where(p => p.RemindedToday).ToList())));
        }

        return (new LoggingReminderArgs(null, fresh.Select(p => p.Id).Order().ToList()),
            new ProtonPreview($"Remind {fresh.Count} {(fresh.Count == 1 ? "person" : "people")} to log their hours", changes,
                "Each gets a notification asking them to log this week's hours. Nobody can remind them again today.",
                Confirm: ProtonConfirm.TwoStep, Area: DomainCodes.Design,
                Reach: $"Sends one notification to each of {fresh.Count} {(fresh.Count == 1 ? "person" : "people")}."),
            null);
    }

    // the who-isn't-logging page, which shows who was reminded today
    protected override ProtonResultPlace PlaceOf(LoggingReminderArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.NotLogging, DomainCodes.Design);

    protected override object? RequestOf(LoggingReminderArgs args) => null;

    protected override async Task<ProtonActionDone> ExecuteAsync(LoggingReminderArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var list = await notLogging.ListAsync(cancellationToken);
        var now = list.People.Where(p => !p.RemindedToday && (args.UserId is null || p.Id == args.UserId)).Select(p => p.Id).Order().ToList();
        if (!now.SequenceEqual(args.Reminded))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "Who would be reminded changed since Proton proposed this. Ask again.");
        }

        var sent = args.UserId is { } userId
            ? await notLogging.RemindAsync(userId, cancellationToken)
            : await notLogging.RemindAllAsync(cancellationToken);
        return new ProtonActionDone(
            sent.Reminded == 1 ? "Sent 1 reminder to log hours." : $"Sent {sent.Reminded} reminders to log hours.",
            "hours_reminder", args.UserId ?? 0, []);
    }
}

internal static class LoggingReminderText
{
    public static string Names(IReadOnlyList<NotLoggingPersonResponse> people)
        => people.Count <= 12
            ? string.Join(", ", people.Select(p => p.Name))
            : string.Join(", ", people.Take(12).Select(p => p.Name)) + $" and {people.Count - 12} more";
}
