using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.WorkEntries;
using ID_Indetails.api.DTO.Response.WorkEntries;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.WorkEntries.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public enum ProtonReopenStep
{
    Reopen,
    End,
}

/// <param name="Month">yyyy-MM.</param>
/// <param name="Before">The month's reopening as proposed (<see cref="ReopenText.Signature"/>): if it changed since, the change is refused.</param>
public sealed record ReopenMonthArgs(ProtonReopenStep Step, string Month, string Before, ReopenMonthRequest? Request);

public sealed record ReopenMonthInput : ProtonActionInput
{
    [Description("reopen (or move the last day of a month already reopened), or end (lock a reopened month again now).")]
    public required ProtonReopenStep Step { get; init; }

    [Description("The closed month, yyyy-MM.")]
    public required string Month { get; init; }

    [Description("reopen: the last day work in it can still change, today or later, exactly as the user gave it.")]
    public DateOnly? OpenUntil { get; init; }

    [Description("reopen: why, in the user's words; kept with it and shown to whoever reads the reopened months.")]
    public string? Note { get; init; }
}

/// <summary>
/// Opens a closed month again for logging until a day, or locks it again now, through PUT and DELETE
/// /api/reopened-months/{yyyy-MM} once confirmed. While it is open people log, change and remove their own work in it,
/// and that month's salaries and project costs follow the work.
/// </summary>
public sealed class ProposeReopenMonthTool(IReopenedMonthService months) : ProtonActionTool<ReopenMonthInput, ReopenMonthArgs>
{
    public override string Name => "propose_reopen_month";

    public override string Description =>
        "Propose reopening a closed month for logging until a day the user gives (today or later), or locking a reopened " +
        "month again now. While it is open, people log, change and remove their own work in it with no approval, so that " +
        "month's salaries and project costs change as the work comes in. Design staff are told when it opens.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // reopening and ending share one policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ReopenedMonthsController>(nameof(ReopenedMonthsController.Reopen));

    protected override async Task<(ReopenMonthArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ReopenMonthInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var first = ReopenText.MonthOf(input.Month);
        var month = first.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var name = OverheadText.Month(first);
        var open = (await months.OpenAsync(cancellationToken)).FirstOrDefault(m => m.Month == month);
        var before = ReopenText.Signature(open);
        if (input.Step == ProtonReopenStep.End)
        {
            if (open is null)
            {
                throw new ProtonToolInputException($"{name} isn't reopened: list_reopened_months has the ones that are.");
            }

            return (new ReopenMonthArgs(input.Step, month, before, null),
                new ProtonPreview($"Lock {name} again", [new ProtonChange("Logging", $"open until {ReopenText.Day(open.OpenUntil)}", "locked now")],
                    "Nobody can log, change or remove work in it from then on. Work already logged in it stays. Nobody is told.",
                    Area: DomainCodes.Design),
                null);
        }

        var until = input.OpenUntil ?? throw new ProtonToolInputException("Ask the user until which day the month stays open, and pass it as open_until.");
        PeopleText.Refuse(ReopenRules.Check(first, until, context.Today));
        var note = SettingsText.Clean(input.Note ?? string.Empty);
        if (note is { Length: > 255 })
        {
            throw new ProtonToolInputException("Keep the note to 255 characters.");
        }

        if (open is not null && open.OpenUntil == until && open.Note == (note ?? string.Empty))
        {
            throw new ProtonToolInputException($"{name} is already open until {ReopenText.Day(until)}.");
        }

        var changes = new List<ProtonChange>
        {
            new("Logging", open is null ? "closed" : $"open until {ReopenText.Day(open.OpenUntil)}", $"open until {ReopenText.Day(until)}"),
        };
        if (note is not null)
        {
            changes.Add(new ProtonChange("Why", string.IsNullOrWhiteSpace(open?.Note) ? null : open.Note, note));
        }

        return (new ReopenMonthArgs(input.Step, month, before, new ReopenMonthRequest(until, note)),
            new ProtonPreview(open is null ? $"Reopen {name} for logging" : $"Keep {name} open until {ReopenText.Day(until)}", changes,
                "Until that day people log, change and remove their own work in it with no approval, under every other rule; " +
                "that month's salaries and project costs change as the work comes in. It locks again by itself after that day.",
                Confirm: ProtonConfirm.Typed, Phrase: name, Area: DomainCodes.Design,
                Reach: "Every Design staff member is told it is open."),
            null);
    }

    // Design's Time settings, which list the reopened months
    protected override ProtonResultPlace PlaceOf(ReopenMonthArgs args, ProtonActionDone done)
        => ProtonResultPlace.InSettings(ProtonSettingsSection.Time, DomainCodes.Design);

    protected override object? RequestOf(ReopenMonthArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(ReopenMonthArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var open = (await months.OpenAsync(cancellationToken)).FirstOrDefault(m => m.Month == args.Month);
        if (ReopenText.Signature(open) != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "That month's reopening changed since Proton proposed this. Ask again.");
        }

        var name = OverheadText.Month(ReopenText.MonthOf(args.Month));
        if (args.Step == ProtonReopenStep.End)
        {
            await months.EndAsync(args.Month, cancellationToken);
            return new ProtonActionDone($"Locked {name} again.", "reopened_month", 0, []);
        }

        var reopened = await months.ReopenAsync(args.Month, args.Request!, cancellationToken);
        return new ProtonActionDone($"Reopened {name} for logging until {ReopenText.Day(reopened.OpenUntil)}.", "reopened_month", 0, []);
    }
}

internal static class ReopenText
{
    public static DateOnly MonthOf(string month)
        => DateOnly.TryParseExact(month.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
            ? first
            : throw new ProtonToolInputException("Give the month as yyyy-MM, e.g. 2026-10.");

    public static string Day(DateOnly day) => day.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Signature(ReopenedMonthResponse? open) => open is null ? "closed" : $"{open.OpenUntil:yyyy-MM-dd}|{open.Note}";
}
