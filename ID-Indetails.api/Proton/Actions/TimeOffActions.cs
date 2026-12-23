using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.TimeOff;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.TimeOff;
using ID_Indetails.api.DTO.Response.TimeOff;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.TimeOff.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public enum ProtonMyTimeOffStep
{
    Ask,
    Withdraw,
}

public sealed record MyTimeOffArgs(ProtonMyTimeOffStep Step, AskTimeOffRequest? Ask, long? RequestId);

public sealed record MyTimeOffInput : ProtonActionInput
{
    [Description("ask (whole days off, from tomorrow on) or withdraw (take back one of the user's own requests while it is still pending).")]
    public required ProtonMyTimeOffStep Step { get; init; }

    [Description("ask: the first day off.")]
    public DateOnly? FirstDay { get; init; }

    [Description("ask: the last day off (the first day again for a single day).")]
    public DateOnly? LastDay { get; init; }

    [Description("ask: why, in the user's own words (required; only the super admins see it). Ask them when they gave none.")]
    public string? Reason { get; init; }

    [Description("withdraw: the request's id, from list_my_time_off.")]
    public long? RequestId { get; init; }
}

/// <summary>
/// A Design employee asking for their own time off, or taking back their own pending request, through
/// POST /api/me/time-off and /{id}/withdraw once confirmed. The super admins decide it, paid or unpaid.
/// </summary>
public sealed class ProposeMyTimeOffTool(ITimeOffService timeOff) : ProtonActionTool<MyTimeOffInput, MyTimeOffArgs>
{
    public override string Name => "propose_my_time_off";

    public override string Description =>
        "Propose asking for time off for the user themselves (whole days, from tomorrow and at most six months ahead, " +
        "with their reason), or taking back one of their own requests while it is still pending. The super admins decide " +
        "it, paid or unpaid; nothing is asked until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    // asking and withdrawing share their policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<MeTimeOffController>(nameof(MeTimeOffController.Ask));

    protected override async Task<(MyTimeOffArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        MyTimeOffInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var mine = await timeOff.MineAsync(cancellationToken);
        if (input.Step == ProtonMyTimeOffStep.Withdraw)
        {
            var asked = mine.FirstOrDefault(r => r.Id == input.RequestId)
                        ?? throw new ProtonToolInputException("That isn't one of the user's requests: list_my_time_off has their ids.");
            PeopleText.Refuse(TimeOffRules.CheckPending(asked.Status));
            return (new MyTimeOffArgs(input.Step, null, asked.Id),
                new ProtonPreview("Take back your time-off request",
                    [new ProtonChange("Days", null, TimeOffActionText.Days(asked.FirstDay, asked.LastDay)), new ProtonChange("Status", "pending", "withdrawn")],
                    "The super admins are told. You can ask again later."),
                null);
        }

        if (input.FirstDay is not { } first || input.LastDay is not { } last)
        {
            throw new ProtonToolInputException("Give the first and the last day off.");
        }

        var reason = AccessText.Clean(input.Reason ?? string.Empty)
                     ?? throw new ProtonToolInputException("Ask the user why they need the time off: only the super admins see it.");
        PeopleText.Refuse(TimeOffRules.CheckRequest(first, last, context.Today, hasWorkingDay: true,
            overlapsOwn: mine.Any(r => TimeOffRules.Holds(r.Status) && r.FirstDay <= last && r.LastDay >= first), excused: false));
        var request = new AskTimeOffRequest { FirstDay = first, LastDay = last, Reason = reason };
        return (new MyTimeOffArgs(input.Step, request, null),
            new ProtonPreview("Ask for time off",
                [
                    new ProtonChange("Days", null, TimeOffActionText.Days(first, last)),
                    new ProtonChange("Reason", null, reason),
                    new ProtonChange("Status", null, "waiting for a super admin"),
                ],
                "A super admin decides it, paid or unpaid, and you are told. Only your working days count. You can take it back while it waits."),
            null);
    }

    protected override object? RequestOf(MyTimeOffArgs args) => args.Ask;

    protected override async Task<ProtonActionDone> ExecuteAsync(MyTimeOffArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.Step == ProtonMyTimeOffStep.Withdraw)
        {
            var withdrawn = await timeOff.WithdrawAsync(args.RequestId!.Value, cancellationToken);
            return new ProtonActionDone("Took back your time-off request.", "time_off", withdrawn.Id, []);
        }

        var asked = await timeOff.AskAsync(args.Ask!, cancellationToken);
        return new ProtonActionDone(
            $"Asked for time off {TimeOffActionText.Days(asked.FirstDay, asked.LastDay)} ({TimeOffActionText.WorkingDays(asked.WorkingDays)}). A super admin decides it.",
            "time_off", asked.Id, []);
    }

    // the employee's own time off, where the request now waits (or no longer does)
    protected override ProtonResultPlace PlaceOf(MyTimeOffArgs args, ProtonActionDone done) => ProtonResultPlace.OnPage(ProtonPage.MyTimeOff, DomainCodes.Design);
}

public enum ProtonTimeOffStep
{
    Approve,
    Decline,
    Reject,
    Change,
    Record,
}

/// <param name="Before">The request as proposed (<see cref="TimeOffActionText.Signature"/>): if it changed since, the change is refused.</param>
public sealed record TimeOffDecisionArgs(
    ProtonTimeOffStep Step,
    long? RequestId,
    string? Before,
    ApproveTimeOffRequest? Approve,
    TimeOffNoteRequest? Note,
    ChangeTimeOffRequest? Change,
    RecordStaffTimeOffRequest? Record);

public sealed record TimeOffDecisionInput : ProtonActionInput
{
    [Description("approve (a pending request, paid or unpaid), decline (a pending request), reject (take approved time off " +
                 "back from today: the days before stay time off), change (correct approved time off's days or pay, past " +
                 "days included), or record (time off for a support staff member, who can't ask: it counts at once).")]
    public required ProtonTimeOffStep Step { get; init; }

    [Description("approve, decline, reject, change: the request's id, from list_time_off.")]
    public long? RequestId { get; init; }

    [Description("record: the support staff member's user id.")]
    public long? UserId { get; init; }

    [Description("approve and record: whether the days off are paid, exactly as the user said (each unpaid working day " +
                 "comes off the person's salary); ask them when they didn't say, never assume. change: only when the user " +
                 "said the pay changes.")]
    public bool? IsPaid { get; init; }

    [Description("change: the new first day (leave out to keep it). record: the first day.")]
    public DateOnly? FirstDay { get; init; }

    [Description("change: the new last day (leave out to keep it). record: the last day.")]
    public DateOnly? LastDay { get; init; }

    [Description("approve, decline, reject, record: a note in the user's own words, up to 500 characters; leave it out " +
                 "when they gave none. change: why it changes, required, in the user's words: the person is told it.")]
    public string? Note { get; init; }
}

/// <summary>
/// Deciding time off, for holders of time_off:decide (the super admins): approving a pending request paid or unpaid,
/// declining it, taking approved time off back, correcting its days or pay, or recording a support staff member's, through
/// the time-off endpoints once confirmed. What is paid is only ever what the user said. The person's name is typed to
/// confirm: it changes what they are paid.
/// </summary>
public sealed class ProposeTimeOffDecisionTool(ITimeOffService timeOff, IEmployeeService employees)
    : ProtonActionTool<TimeOffDecisionInput, TimeOffDecisionArgs>
{
    /// <summary>How far back the past requests are looked through for one by its id: 20 pages of 100.</summary>
    private const int MaxPages = 20;

    public override string Name => "propose_time_off_decision";

    public override string Description =>
        "Propose deciding time off (for those who decide it): approve a pending request, paid or unpaid exactly as the user " +
        "said (ask when they didn't), decline it, take approved time off back from today, correct approved time off's " +
        "days or pay (with the user's reason), or record time off for a support staff member, who can't ask. The card " +
        "shows the days, the working days, paid or not, the working days taken this year and the meetings during it; the " +
        "user types the person's name to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // approve, decline, reject, change and recording for support staff share one policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<TimeOffController>(nameof(TimeOffController.Approve));

    protected override async Task<(TimeOffDecisionArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        TimeOffDecisionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Step == ProtonTimeOffStep.Record)
        {
            return await ProposeRecordAsync(input, context, cancellationToken);
        }

        var asked = await FindAsync(input.RequestId ?? throw new ProtonToolInputException("Give the request's id: list_time_off has them."), cancellationToken)
                    ?? throw new ProtonToolInputException($"There is no time-off request {input.RequestId}: list_time_off has their ids.");
        var name = asked.Person?.Name ?? throw new ProtonToolInputException("That request has no person to name.");
        var person = new ProtonRef(ProtonRefType.Person, asked.Person.Id, name, DomainCodes.Design);
        var before = TimeOffActionText.Signature(asked);
        var days = TimeOffActionText.Days(asked.FirstDay, asked.LastDay);
        var note = AccessText.Clean(input.Note ?? string.Empty);
        var weighed = TimeOffActionText.Weighed(asked);

        switch (input.Step)
        {
            case ProtonTimeOffStep.Approve:
            {
                PeopleText.Refuse(TimeOffRules.CheckApprove(asked.Status, asked.FirstDay, context.Today, excused: false));
                var isPaid = input.IsPaid ?? throw new ProtonToolInputException("Ask the user whether the time off is paid or unpaid, and pass their answer as is_paid.");
                var changes = new List<ProtonChange>
                {
                    new("Status", "pending", "approved"),
                    new("Days", null, days),
                    new("Working days", null, TimeOffActionText.WorkingDays(asked.WorkingDays)),
                    new("Paid", null, TimeOffActionText.Paid(isPaid)),
                    new("Their reason", null, asked.Reason),
                };
                changes.AddRange(weighed);
                TimeOffActionText.AddNote(changes, note);
                return (new TimeOffDecisionArgs(input.Step, asked.Id, before, new ApproveTimeOffRequest { IsPaid = isPaid, Note = note }, null, null, null),
                    new ProtonPreview($"Approve {name}'s time off", changes,
                        (isPaid
                            ? "Those days are off with their pay whole, and no hours are expected of them."
                            : "Each unpaid working day comes off their salary for its month, and no hours are expected of them.") +
                        " They are told; their department hears on the first day. Meetings they are already in stay.",
                        Confirm: ProtonConfirm.Typed, Phrase: name, Area: DomainCodes.Design),
                    person);
            }
            case ProtonTimeOffStep.Decline:
            {
                PeopleText.Refuse(TimeOffRules.CheckPending(asked.Status));
                var changes = new List<ProtonChange> { new("Status", "pending", "declined"), new("Days", null, days), new("Their reason", null, asked.Reason) };
                TimeOffActionText.AddNote(changes, note);
                return (new TimeOffDecisionArgs(input.Step, asked.Id, before, null, new TimeOffNoteRequest { Note = note }, null, null),
                    new ProtonPreview($"Decline {name}'s time off", changes, "They are told. Nothing else changes, and they can ask again.",
                        Confirm: ProtonConfirm.Typed, Phrase: name, Area: DomainCodes.Design),
                    person);
            }
            case ProtonTimeOffStep.Reject:
            {
                PeopleText.Refuse(TimeOffRules.CheckReject(asked.Status, asked.LastDay, context.Today));
                var started = asked.FirstDay <= context.Today;
                var kept = asked.FirstDay < context.Today ? TimeOffActionText.Days(asked.FirstDay, context.Today.AddDays(-1)) : "none";
                var changes = new List<ProtonChange>
                {
                    new("Status", "approved", "rejected"),
                    new("Days off", days, kept),
                    new("Paid", null, TimeOffActionText.Paid(asked.IsPaid == true)),
                };
                TimeOffActionText.AddNote(changes, note);
                return (new TimeOffDecisionArgs(input.Step, asked.Id, before, null, new TimeOffNoteRequest { Note = note }, null, null),
                    new ProtonPreview($"Take back {name}'s time off", changes,
                        (asked.FirstDay < context.Today
                            ? "The days before today stay time off, paid or unpaid as approved; from today they work as usual, with the usual hours."
                            : "No day of it is taken: they work as usual, with the usual hours.") +
                        " They are told" + (started ? ", and their department hears they are back." : "."),
                        Confirm: ProtonConfirm.Typed, Phrase: name, Area: DomainCodes.Design, Irreversible: true),
                    person);
            }
            default:
            {
                var reason = note ?? throw new ProtonToolInputException("Ask the user why the time off changes: the person is told the reason.");
                var first = input.FirstDay ?? asked.FirstDay;
                var last = input.LastDay ?? asked.LastDay;
                var isPaid = input.IsPaid ?? asked.IsPaid == true;
                PeopleText.Refuse(TimeOffRules.CheckChange(asked.Status, first, last, context.Today,
                    first == asked.FirstDay && last == asked.LastDay && isPaid == asked.IsPaid, hasWorkingDay: true, overlap: null, [], null, []));
                var changes = new List<ProtonChange>
                {
                    new("Days", days, TimeOffActionText.Days(first, last)),
                    new("Paid", TimeOffActionText.Paid(asked.IsPaid == true), TimeOffActionText.Paid(isPaid)),
                    new("Why", null, reason),
                };
                return (new TimeOffDecisionArgs(input.Step, asked.Id, before, null, null,
                        new ChangeTimeOffRequest { FirstDay = first, LastDay = last, IsPaid = isPaid, Reason = reason }, null),
                    new ProtonPreview($"Change {name}'s time off", changes,
                        "Their pay, hours and reminders follow at once, past months included. They are told, with the reason.",
                        Confirm: ProtonConfirm.Typed, Phrase: name, Area: DomainCodes.Design),
                    person);
            }
        }
    }

    /// <summary>A support staff member's time off: they can't ask, so a super admin records it, approved at once.</summary>
    private async Task<(TimeOffDecisionArgs, ProtonPreview, ProtonRef?)> ProposeRecordAsync(
        TimeOffDecisionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var staff = await employees.GetAsync(input.UserId ?? throw new ProtonToolInputException("Give the support staff member's user id."), cancellationToken);
        if (staff.Role != RoleCodes.Staff)
        {
            throw new ProtonToolInputException("Time off is recorded only for support staff: Design employees ask for theirs, and it is decided from their request.");
        }

        if (input.FirstDay is not { } first || input.LastDay is not { } last)
        {
            throw new ProtonToolInputException("Give the first and the last day off.");
        }

        var isPaid = input.IsPaid ?? throw new ProtonToolInputException("Ask the user whether the time off is paid or unpaid, and pass their answer as is_paid.");
        PeopleText.Refuse(TimeOffRules.CheckRecorded(first, last, context.Today, staff.Status == UserStatus.Active, hasWorkingDay: true, overlaps: false));
        var name = AccessText.Name(staff);
        var note = AccessText.Clean(input.Note ?? string.Empty);
        var changes = new List<ProtonChange> { new("Days", null, TimeOffActionText.Days(first, last)), new("Paid", null, TimeOffActionText.Paid(isPaid)) };
        TimeOffActionText.AddNote(changes, note);
        return (new TimeOffDecisionArgs(ProtonTimeOffStep.Record, null, null, null, null, null,
                new RecordStaffTimeOffRequest { UserId = staff.Id, FirstDay = first, LastDay = last, IsPaid = isPaid, Note = note }),
            new ProtonPreview($"Record time off for {name}", changes,
                (isPaid ? "Their salary stays whole." : "Each unpaid working day comes off their salary for its month.") +
                " It counts at once, as approved, and nobody is told.",
                Confirm: ProtonConfirm.Typed, Phrase: name, Area: staff.Domain),
            AccessText.Ref(staff));
    }

    protected override object? RequestOf(TimeOffDecisionArgs args)
        => (object?)args.Approve ?? (object?)args.Note ?? (object?)args.Change ?? args.Record;

    protected override async Task<ProtonActionDone> ExecuteAsync(TimeOffDecisionArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.Step == ProtonTimeOffStep.Record)
        {
            var recorded = await timeOff.RecordForStaffAsync(args.Record!, cancellationToken);
            return new ProtonActionDone(
                $"Recorded time off {TimeOffActionText.Days(recorded.FirstDay, recorded.LastDay)}, {TimeOffActionText.Paid(recorded.IsPaid == true)}.",
                "time_off", recorded.Id, []);
        }

        var id = args.RequestId!.Value;
        if (await FindAsync(id, cancellationToken) is not { } current || TimeOffActionText.Signature(current) != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The time off was decided or changed since Proton proposed this. Ask again.");
        }

        var done = args.Step switch
        {
            ProtonTimeOffStep.Approve => await timeOff.ApproveAsync(id, args.Approve!, cancellationToken),
            ProtonTimeOffStep.Decline => await timeOff.DeclineAsync(id, args.Note!, cancellationToken),
            ProtonTimeOffStep.Reject => await timeOff.RejectAsync(id, args.Note!, cancellationToken),
            _ => await timeOff.ChangeAsync(id, args.Change!, cancellationToken),
        };
        var who = done.Person?.Name ?? "their";
        var message = args.Step switch
        {
            ProtonTimeOffStep.Approve => $"Approved {who}'s time off, {TimeOffActionText.Paid(done.IsPaid == true)}.",
            ProtonTimeOffStep.Decline => $"Declined {who}'s time off.",
            ProtonTimeOffStep.Reject => $"Took back {who}'s time off.",
            _ => $"Changed {who}'s time off to {TimeOffActionText.Days(done.FirstDay, done.LastDay)}, {TimeOffActionText.Paid(done.IsPaid == true)}.",
        };
        return new ProtonActionDone(message, "time_off", done.Id,
            done.Person is { } p ? [new ProtonRef(ProtonRefType.Person, p.Id, p.Name, DomainCodes.Design)] : []);
    }

    // the company's time-off page, where the deciders see every request and the time off recorded
    protected override ProtonResultPlace PlaceOf(TimeOffDecisionArgs args, ProtonActionDone done) => ProtonResultPlace.OnPage(ProtonPage.TimeOff);

    /// <summary>
    /// A request by its id, as the decider's own list shows it: there is no endpoint for one request, so the pending,
    /// current and past views are looked through in turn.
    /// </summary>
    private async Task<TimeOffResponse?> FindAsync(long id, CancellationToken cancellationToken)
    {
        foreach (var view in new[] { TimeOffView.Pending, TimeOffView.Current, TimeOffView.Past })
        {
            for (var page = 1; page <= MaxPages; page++)
            {
                var list = await timeOff.ListAsync(new TimeOffListQuery { View = view, Page = page, PageSize = 100 }, cancellationToken);
                if (list.Items.FirstOrDefault(r => r.Id == id) is { } found)
                {
                    return found;
                }

                if (page * 100 >= list.TotalCount)
                {
                    break;
                }
            }
        }

        return null;
    }
}

internal static class TimeOffActionText
{
    public static string Day(DateOnly day) => day.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Days(DateOnly first, DateOnly last) => first == last ? Day(first) : $"{Day(first)} to {Day(last)}";

    public static string WorkingDays(int days) => days == 1 ? "1 working day" : $"{days} working days";

    public static string Paid(bool isPaid) => isPaid ? "paid" : "unpaid";

    /// <summary>What a decision is checked against at Confirm: if any of it differs, someone decided or changed it since the card.</summary>
    public static string Signature(TimeOffResponse r) => $"{r.Status}:{r.FirstDay:yyyy-MM-dd}:{r.LastDay:yyyy-MM-dd}:{r.IsPaid}:{r.EndedOn:yyyy-MM-dd}";

    /// <summary>What the decider weighs: the working days taken this year and the meetings during it.</summary>
    public static IEnumerable<ProtonChange> Weighed(TimeOffResponse r)
    {
        if (r.TakenThisYear is { } taken)
        {
            yield return new ProtonChange("Taken this year", null, WorkingDays(taken));
        }

        if (r.Meetings is { Count: > 0 } meetings)
        {
            yield return new ProtonChange("Meetings during it", null, string.Join("; ",
                meetings.Take(5).Select(m => $"{m.Topic ?? "Meeting"} ({m.StartsAt.ToString("d MMM", CultureInfo.InvariantCulture)})"))
                + (meetings.Count > 5 ? $" and {meetings.Count - 5} more" : string.Empty));
        }
    }

    public static void AddNote(List<ProtonChange> changes, string? note)
    {
        if (note is not null)
        {
            changes.Add(new ProtonChange("Note", null, note));
        }
    }
}
