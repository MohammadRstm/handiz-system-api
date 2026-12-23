using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.Company;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Company.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public enum ProtonHolidayStep
{
    Add,
    Change,
    Remove,
}

public sealed record HolidayStartInput
{
    [Description("One of the holiday's days.")]
    public required DateOnly Day { get; init; }

    [Description("When the holiday starts that day, HH:mm on the quarter hour (e.g. 13:00): a normal working day until then.")]
    public required string Start { get; init; }
}

/// <param name="Before">The holiday as proposed (<see cref="HolidayText.Signature"/>): if it changed since, the change is refused.</param>
public sealed record HolidayArgs(ProtonHolidayStep Step, long? Id, string? Before, SaveHolidayRequest? Request);

public sealed record HolidayInput : ProtonActionInput
{
    [Description("add (a new holiday), change (rename it, or change its days or start times, past days included) or remove.")]
    public required ProtonHolidayStep Step { get; init; }

    [Description("change, remove: the holiday's id, from list_holidays.")]
    public long? HolidayId { get; init; }

    [Description("add: the holiday's name. change: the new name, only when it changes.")]
    public string? Name { get; init; }

    [Description("add: the days it covers (at most 31, they need not follow each other). change: the whole new list of days, only when the days change.")]
    public IReadOnlyList<DateOnly>? Days { get; init; }

    [Description("Days that start at an hour instead of being whole days off. change: the whole new list, only when it changes (an empty list makes every day whole).")]
    public IReadOnlyList<HolidayStartInput>? Starts { get; init; }
}

/// <summary>
/// The company holidays, through POST, PUT and DELETE /api/holidays once confirmed (working_time:manage, the super
/// admins): a paid day off for every Design employee who works that day, so pay follows at once. The card shows how many
/// people already logged hours on the days that change, and the holiday's name is typed to confirm.
/// </summary>
public sealed class ProposeHolidayTool(IHolidayService holidays) : ProtonActionTool<HolidayInput, HolidayArgs>
{
    public override string Name => "propose_holiday";

    public override string Description =>
        "Propose adding a company holiday (a name and its days, some starting at an hour if the user said so), changing " +
        "one's name, days or start times, past days included, or removing one (list_holidays has their ids). A holiday is " +
        "a paid day off for every Design employee who works that day, and every staff member is told. The card shows how " +
        "many people already logged hours on the days that change; the user types the holiday's name to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // adding, changing and removing share one policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<HolidaysController>(nameof(HolidaysController.Create));

    protected override async Task<(HolidayArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        HolidayInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var all = await HolidayText.AllAsync(holidays, context.Today, cancellationToken);
        const string reach = "Every active staff member is told, except you.";
        if (input.Step == ProtonHolidayStep.Add)
        {
            var name = AccessText.Clean(input.Name ?? string.Empty) ?? throw new ProtonToolInputException("Give the holiday's name.");
            var days = (input.Days ?? []).Distinct().Order().ToList();
            if (days.Count == 0)
            {
                throw new ProtonToolInputException("Give the days the holiday covers.");
            }

            var starts = HolidayText.Starts(input.Starts);
            HolidayText.Check(all, null, days, starts);
            var request = new SaveHolidayRequest { Name = name, Days = days, Starts = starts };
            var changes = new List<ProtonChange> { new("Holiday", null, name), new("Days", null, HolidayText.Days(days, starts)) };
            return (new HolidayArgs(input.Step, null, null, request),
                new ProtonPreview($"Add the holiday {name}", changes,
                    HolidayText.Effect + await HolidayText.LoggedAsync(holidays, days, "become overtime", cancellationToken),
                    Confirm: ProtonConfirm.Typed, Phrase: name, Area: "company", Reach: reach),
                null);
        }

        var holiday = all.FirstOrDefault(h => h.Id == input.HolidayId)
                      ?? throw new ProtonToolInputException("Give the holiday's id: list_holidays has them, year by year.");
        var before = HolidayText.Signature(holiday);
        if (input.Step == ProtonHolidayStep.Remove)
        {
            return (new HolidayArgs(input.Step, holiday.Id, before, null),
                new ProtonPreview($"Remove the holiday {holiday.Name}",
                    [new ProtonChange("Holiday", holiday.Name, "removed"), new ProtonChange("Days", HolidayText.Days(holiday.Days, holiday.Starts), "working days again")],
                    "Pay follows at once, closed months included." +
                    await HolidayText.LoggedAsync(holidays, holiday.Days, "lose their overtime mark (unless the day is their time off)", cancellationToken),
                    Confirm: ProtonConfirm.Typed, Phrase: holiday.Name, Area: "company", Irreversible: true, Reach: reach),
                null);
        }

        var renamed = input.Name is null ? holiday.Name : AccessText.Clean(input.Name) ?? throw new ProtonToolInputException("The name can't be empty.");
        var newDays = input.Days is null ? holiday.Days.ToList() : input.Days.Distinct().Order().ToList();
        var newStarts = input.Starts is null
            ? holiday.Starts.Where(s => newDays.Contains(s.Day)).Select(s => new HolidayStartRequest(s.Day, s.Minute)).ToList()
            : HolidayText.Starts(input.Starts);
        HolidayText.Check(all, holiday.Id, newDays, newStarts);
        var oldStarts = holiday.Starts.Select(s => new HolidayStartRequest(s.Day, s.Minute)).ToList();
        if (renamed == holiday.Name && newDays.SequenceEqual(holiday.Days.Order()) && HolidayText.Same(newStarts, oldStarts))
        {
            throw new ProtonToolInputException("The holiday would stay the same: say what should be different.");
        }

        var added = newDays.Except(holiday.Days).ToList();
        var removed = holiday.Days.Except(newDays).ToList();
        var note = "Pay follows at once, closed months included.";
        if (added.Count > 0)
        {
            note += await HolidayText.LoggedAsync(holidays, added, "become overtime", cancellationToken);
        }

        if (removed.Count > 0)
        {
            note += await HolidayText.LoggedAsync(holidays, removed, "lose their overtime mark (unless the day is their time off)", cancellationToken);
        }

        return (new HolidayArgs(input.Step, holiday.Id, before, new SaveHolidayRequest { Name = renamed, Days = newDays, Starts = newStarts }),
            new ProtonPreview($"Change the holiday {holiday.Name}",
                [
                    new ProtonChange("Name", holiday.Name, renamed),
                    new ProtonChange("Days", HolidayText.Days(holiday.Days, oldStarts), HolidayText.Days(newDays, newStarts)),
                ],
                note, Confirm: ProtonConfirm.Typed, Phrase: holiday.Name, Area: "company", Reach: reach),
            null);
    }

    // the company calendar, on the holiday's first day (the month when it was removed)
    protected override ProtonResultPlace PlaceOf(HolidayArgs args, ProtonActionDone done)
        => CompanyPlaces.HolidayAt(args);

    protected override object? RequestOf(HolidayArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(HolidayArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.Step == ProtonHolidayStep.Add)
        {
            var added = await holidays.AddAsync(args.Request!, cancellationToken);
            return new ProtonActionDone($"Added the holiday {added.Name}.", "holiday", added.Id, []);
        }

        var current = (await HolidayText.AllAsync(holidays, context.Today, cancellationToken)).FirstOrDefault(h => h.Id == args.Id);
        if (current is null || HolidayText.Signature(current) != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The holiday changed since Proton proposed this. Ask again.");
        }

        if (args.Step == ProtonHolidayStep.Remove)
        {
            await holidays.DeleteAsync(current.Id, cancellationToken);
            return new ProtonActionDone($"Removed the holiday {current.Name}.", "holiday", current.Id, []);
        }

        var saved = await holidays.UpdateAsync(current.Id, args.Request!, cancellationToken);
        return new ProtonActionDone($"Changed the holiday {saved.Name}: {HolidayText.Days(saved.Days, saved.Starts)}.", "holiday", saved.Id, []);
    }
}

internal static class HolidayText
{
    public const string Effect = "A paid day off for every Design employee who works that day: nothing is expected, and pay follows at once.";

    /// <summary>
    /// Every holiday, from the first year holidays exist to two years ahead: the list is by year, and a holiday is found
    /// by its id among them.
    /// </summary>
    public static async Task<IReadOnlyList<HolidayResponse>> AllAsync(IHolidayService holidays, DateOnly today, CancellationToken cancellationToken)
    {
        var all = new List<HolidayResponse>();
        for (var year = HolidayRules.FirstDay.Year; year <= today.Year + 2; year++)
        {
            all.AddRange(await holidays.ListAsync(year, cancellationToken));
        }

        return all.DistinctBy(h => h.Id).ToList();
    }

    /// <summary>The service's own checks, before the card: the first day holidays exist, a day another holiday covers, the start times.</summary>
    public static void Check(IReadOnlyList<HolidayResponse> all, long? exceptId, IReadOnlyList<DateOnly> days, IReadOnlyList<HolidayStartRequest> starts)
    {
        var taken = all.Where(h => h.Id != exceptId).SelectMany(h => h.Days).Intersect(days).ToList();
        PeopleText.Refuse(HolidayRules.Check(days, taken));
        PeopleText.Refuse(HolidayRules.CheckStarts(days, starts.Select(s => (s.Day, s.Minute)).ToList()));
    }

    public static IReadOnlyList<HolidayStartRequest> Starts(IReadOnlyList<HolidayStartInput>? starts)
        => (starts ?? []).Select(s => new HolidayStartRequest(s.Day, Minute(s.Start))).ToList();

    private static int Minute(string start)
        => TimeOnly.TryParseExact(start.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time.Hour * 60 + time.Minute
            : throw new ProtonToolInputException("Give a start time as HH:mm, e.g. 13:00.");

    public static bool Same(IReadOnlyList<HolidayStartRequest> a, IReadOnlyList<HolidayStartRequest> b)
        => a.OrderBy(s => s.Day).SequenceEqual(b.OrderBy(s => s.Day));

    public static string Days(IEnumerable<DateOnly> days, IEnumerable<HolidayStartResponse> starts)
        => Days(days, starts.Select(s => new HolidayStartRequest(s.Day, s.Minute)).ToList());

    public static string Days(IEnumerable<DateOnly> days, IReadOnlyList<HolidayStartRequest> starts)
        => string.Join(", ", days.Order().Select(d => starts.FirstOrDefault(s => s.Day == d) is { } start
            ? $"{TimeOffActionText.Day(d)} from {start.Minute / 60:00}:{start.Minute % 60:00}"
            : TimeOffActionText.Day(d)));

    /// <summary>How many Design employees already logged hours on the days, as the holiday form shows it first.</summary>
    public static async Task<string> LoggedAsync(IHolidayService holidays, IReadOnlyList<DateOnly> days, string what, CancellationToken cancellationToken)
    {
        var people = (await holidays.HoursAsync(days, cancellationToken)).People;
        return people switch
        {
            0 => " Nobody has logged hours on those days.",
            1 => $" 1 person already logged hours on those days: those hours {what}.",
            _ => $" {people} people already logged hours on those days: those hours {what}.",
        };
    }

    public static string Signature(HolidayResponse h)
        => $"{h.Name}|{string.Join(',', h.Days.Order())}|{string.Join(',', h.Starts.OrderBy(s => s.Day).Select(s => $"{s.Day}@{s.Minute}"))}";
}
