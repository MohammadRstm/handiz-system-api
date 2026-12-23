using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Request.Payroll;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Meetings.Abstraction;
using ID_Indetails.api.Services.Payroll.Abstraction;
using ID_Indetails.api.Services.Portal.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Requirements.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public sealed record WorkingTimeArgs(SetWorkingTimeRequest Request);

public sealed record WorkingTimeInput : ProtonActionInput
{
    [Description("Weekdays worked, 0 = Sunday … 6 = Saturday.")]
    public required IReadOnlyList<int> WorkDays { get; init; }

    [Description("Day start, HH:mm.")]
    public required string Start { get; init; }

    [Description("Day end, HH:mm.")]
    public required string End { get; init; }

    public required int BreakMinutes { get; init; }

    [Description("How overtime hours count against normal ones (1.5 for time and a half). Default the current one.")]
    public decimal? OvertimeMultiplier { get; init; }

    [Description("Today or later. Default today.")]
    public DateOnly? EffectiveFrom { get; init; }
}

/// <summary>
/// A new company working week, through POST /api/company/working-time once confirmed. It changes how everyone's hours
/// and overtime count from that day; the card says so in words, with no amounts.
/// </summary>
public sealed class ProposeWorkingTimeTool(IWorkingTimeService workingTime, IEmployeeService employees) : ProtonActionTool<WorkingTimeInput, WorkingTimeArgs>
{
    public override string Name => "propose_working_time";

    public override string Description =>
        "Propose a new company working week (days, hours, break, overtime multiplier) from a day. It changes how " +
        "everyone's hours and overtime count from then. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<CompanyController>(nameof(CompanyController.SetWorkingTime));

    protected override async Task<(WorkingTimeArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        WorkingTimeInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = (await workingTime.GetAsync(cancellationToken)).Current;
        var request = new SetWorkingTimeRequest
        {
            EffectiveFrom = input.EffectiveFrom, WorkDays = input.WorkDays.Distinct().Order().ToList(),
            StartMinute = PayRulesText.Minute(input.Start), EndMinute = PayRulesText.Minute(input.End), BreakMinutes = input.BreakMinutes,
            OvertimeMultiplier = input.OvertimeMultiplier ?? current.OvertimeMultiplier,
        };
        var changes = new List<ProtonChange>();
        SettingsText.Compare(changes, "Work days", PayRulesText.Days(current.WorkDays), PayRulesText.Days(request.WorkDays));
        SettingsText.Compare(changes, "Hours", PayRulesText.Hours(current.StartMinute, current.EndMinute), PayRulesText.Hours(request.StartMinute, request.EndMinute));
        SettingsText.Compare(changes, "Break", $"{current.BreakMinutes} min", $"{request.BreakMinutes} min");
        SettingsText.Compare(changes, "Overtime counts", $"×{current.OvertimeMultiplier:0.##}", $"×{request.OvertimeMultiplier:0.##}");
        if (changes.Count == 0)
        {
            throw new ProtonToolInputException("Nothing would change: say what should be different.");
        }

        changes.Add(new ProtonChange("From", null, ProjectText.Date(request.EffectiveFrom ?? context.Today)));
        return (new WorkingTimeArgs(request),
            new ProtonPreview("Change the company's working week", changes,
                "From that day, everyone's required hours and overtime count by the new week; earlier days stay as they were. People with a week of their own keep it.",
                Area: "company", Reach: await SettingsText.ReachAsync(employees, null, cancellationToken)),
            null);
    }

    // Design's Time settings, where the default working week sits
    protected override ProtonResultPlace PlaceOf(WorkingTimeArgs args, ProtonActionDone done)
        => ProtonResultPlace.InSettings(ProtonSettingsSection.Time, DomainCodes.Design);

    protected override object RequestOf(WorkingTimeArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(WorkingTimeArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await workingTime.SetAsync(args.Request, cancellationToken);
        return new ProtonActionDone("Set the new working week.", "working_time", 1, []);
    }
}

public sealed record ScheduleDayInput
{
    [Description("0 = Sunday … 6 = Saturday.")]
    public required int Weekday { get; init; }

    [Description("HH:mm.")]
    public required string Start { get; init; }

    [Description("HH:mm.")]
    public required string End { get; init; }
}

public sealed record ScheduleArgs(long UserId, SetScheduleRequest Request);

public sealed record ScheduleInput : ProtonActionInput
{
    [Description("From find.")]
    public required long UserId { get; init; }

    [Description("Back to the company's week.")]
    public bool FollowsCompanyWeek { get; init; }

    [Description("Their own working days; a weekday left out is a day off.")]
    public IReadOnlyList<ScheduleDayInput>? Days { get; init; }

    [Description("Tomorrow or later is safest; default today.")]
    public DateOnly? EffectiveFrom { get; init; }
}

/// <summary>Gives someone a working week of their own, or puts them back on the company's, through PUT /api/employees/{id}/schedule once confirmed.</summary>
public sealed class ProposeScheduleTool(IEmployeeService employees, IScheduleService schedules) : ProtonActionTool<ScheduleInput, ScheduleArgs>
{
    public override string Name => "propose_schedule";

    public override string Description =>
        "Propose a working week of someone's own (days and hours), or putting them back on the company's week, from a " +
        "day. It changes how their hours and overtime count. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SchedulesController>(nameof(SchedulesController.Set));

    protected override async Task<(ScheduleArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ScheduleInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var person = await employees.GetAsync(input.UserId, cancellationToken);
        if (!input.FollowsCompanyWeek && input.Days is not { Count: > 0 })
        {
            throw new ProtonToolInputException("Give their working days, or follows_company_week.");
        }

        var request = new SetScheduleRequest
        {
            EffectiveFrom = input.EffectiveFrom, FollowsDefault = input.FollowsCompanyWeek,
            Days = input.FollowsCompanyWeek ? [] : input.Days!.Select(d => new ScheduleDayRequest(d.Weekday, PayRulesText.Minute(d.Start), PayRulesText.Minute(d.End))).ToList(),
        };
        var after = input.FollowsCompanyWeek
            ? "the company's week"
            : string.Join(", ", request.Days.OrderBy(d => d.Weekday).Select(d => $"{PayRulesText.Day(d.Weekday)} {PayRulesText.Hours(d.StartMinute, d.EndMinute)}"));
        return (new ScheduleArgs(person.Id, request),
            new ProtonPreview($"Change {AccessText.Name(person)}'s working week",
                [new ProtonChange("Week", null, after), new ProtonChange("From", null, ProjectText.Date(request.EffectiveFrom ?? context.Today))],
                "Their required hours and overtime count by it from that day."),
            AccessText.Ref(person));
    }

    // the schedules page, which lists everyone's week
    protected override ProtonResultPlace PlaceOf(ScheduleArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.Schedules);

    protected override object RequestOf(ScheduleArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(ScheduleArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var schedule = await schedules.SetAsync(args.UserId, args.Request, cancellationToken);
        return new ProtonActionDone($"Set {schedule.Name}'s working week.", "schedule", args.UserId, []);
    }
}

/// <param name="RemoveId">Set to remove that excuse instead of adding one; <paramref name="Request"/> is then empty.</param>
public sealed record HourExcuseArgs(long UserId, AddHourExcuseRequest? Request, long? RemoveId = null);

public sealed record HourExcuseInput : ProtonActionInput
{
    [Description("From find.")]
    public required long UserId { get; init; }

    [Description("The month, YYYY-MM.")]
    public required string Month { get; init; }

    [Description("A number of minutes excused that month; or give days.")]
    public int? Minutes { get; init; }

    [Description("Days of that month excused, each worth the day's required hours.")]
    public IReadOnlyList<DateOnly>? Days { get; init; }

    [Description("Whether the excused time is paid: true only when the user said it is paid, false when they said unpaid " +
                 "(an unpaid excuse is taken off their pay). If they said neither, ask them; never assume.")]
    public bool? IsPaid { get; init; }

    [Description("A note kept with the excuse (why), in the user's own words, up to 255 characters. Leave it out when they gave none.")]
    public string? Note { get; init; }

    [Description("Instead of adding an excuse, remove this one (from list_hour_excuses, in the same month). Leave minutes and days out.")]
    public long? RemoveExcuseId { get; init; }
}

/// <summary>
/// Excuses some of someone's required hours in a month (sick days, an errand), through POST
/// /api/employees/{id}/hour-excuses once confirmed, or takes an excuse back off (DELETE /api/hour-excuses/{id}, the
/// person's name shown on the card to check). The card says what is excused, never what it is worth.
/// </summary>
public sealed class ProposeHourExcuseTool(IEmployeeService employees, IHourExcuseService excuses, ISalaryService salaries)
    : ProtonActionTool<HourExcuseInput, HourExcuseArgs>
{
    public override string Name => "propose_hour_excuse";

    public override string Description =>
        "Propose excusing some of someone's required hours in a month: a number of minutes, or whole days, paid or unpaid " +
        "as the user said (ask them when they didn't: an unpaid excuse is taken off the person's pay), with their note if " +
        "they gave one; or removing an excuse already recorded (list_hour_excuses has the ids). Nothing changes until the " +
        "user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<HourExcusesController>(nameof(HourExcusesController.Add));

    protected override async Task<(HourExcuseArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        HourExcuseInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.RemoveExcuseId is { } removeId)
        {
            return await ProposeRemoveAsync(input, removeId, cancellationToken);
        }

        if (input.Minutes is null == input.Days is not { Count: > 0 })
        {
            throw new ProtonToolInputException("Give minutes or days, one of the two.");
        }

        // an unpaid excuse is taken off the person's pay: it is never assumed either way
        if (input.IsPaid is not { } isPaid)
        {
            throw new ProtonToolInputException("Ask the user whether the excused time is paid or unpaid, and pass their answer as is_paid.");
        }

        var person = await employees.GetAsync(input.UserId, cancellationToken);
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        var request = input.Minutes is { } minutes
            ? new AddHourExcuseRequest { Month = input.Month.Trim(), Kind = ExcuseKind.Minutes, Minutes = minutes, IsPaid = isPaid, Note = note }
            : new AddHourExcuseRequest { Month = input.Month.Trim(), Kind = ExcuseKind.Days, Days = input.Days!.Distinct().Order().ToList(), IsPaid = isPaid, Note = note };
        var what = request.Kind == ExcuseKind.Minutes
            ? WorkText.Hours(request.Minutes!.Value)
            : string.Join(", ", request.Days.Select(d => ProjectText.Date(d)));
        var changes = new List<ProtonChange>
        {
            new("Month", null, request.Month), new("Excused", null, what), new("Paid", null, isPaid ? "paid" : "unpaid"),
        };
        if (note is not null)
        {
            changes.Add(new ProtonChange("Note", null, note));
        }

        return (new HourExcuseArgs(person.Id, request),
            new ProtonPreview($"Excuse some of {AccessText.Name(person)}'s hours", changes,
                isPaid
                    ? "They aren't counted as missing hours that month, and their pay stays whole."
                    : "They aren't counted as missing hours that month, and the excused time is taken off their pay."),
            AccessText.Ref(person));
    }

    /// <summary>Takes an excuse back off. It pays on the month's hours, so the person's name is typed.</summary>
    private async Task<(HourExcuseArgs, ProtonPreview, ProtonRef?)> ProposeRemoveAsync(HourExcuseInput input, long excuseId, CancellationToken cancellationToken)
    {
        if (input.Minutes is not null || input.Days is { Count: > 0 })
        {
            throw new ProtonToolInputException("Either add an excuse (minutes or days) or remove one (remove_excuse_id), not both.");
        }

        var person = await employees.GetAsync(input.UserId, cancellationToken);
        var excuse = (await ExcusesOfAsync(person.Id, input.Month, cancellationToken)).FirstOrDefault(e => e.Id == excuseId)
            ?? throw new NotFoundException("Excuse not found.");
        var name = AccessText.Name(person);
        var what = excuse.Kind switch
        {
            ExcuseKind.Minutes => WorkText.Hours(excuse.Minutes ?? 0),
            ExcuseKind.Days => string.Join(", ", excuse.Days.Select(d => ProjectText.Date(d))),
            _ => "the whole month",
        };
        return (new HourExcuseArgs(person.Id, null, excuse.Id),
            new ProtonPreview($"Take an excuse off {name}'s hours",
                [new ProtonChange("Month", null, excuse.Month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)), new ProtonChange("Excused", what, "removed")],
                "Those hours count as required again that month.",
                Confirm: ProtonConfirm.Typed, Phrase: name),
            AccessText.Ref(person));
    }

    /// <summary>The month's excuses, as the salary detail lists them (which needs the permission to view salaries).</summary>
    private async Task<IReadOnlyList<DTO.Response.Payroll.HourExcuseResponse>> ExcusesOfAsync(long userId, string month, CancellationToken cancellationToken)
        => (await salaries.GetAsync(userId, new SalaryMonthQuery { Month = month.Trim() }, cancellationToken)).Excuses;

    // the salaries page, whose person drawer lists a month's excuses
    protected override ProtonResultPlace PlaceOf(HourExcuseArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.Salaries);

    protected override object? RequestOf(HourExcuseArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(HourExcuseArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.RemoveId is { } removeId)
        {
            await excuses.DeleteAsync(removeId, cancellationToken);
            return new ProtonActionDone("Took the excuse off.", "hour_excuse", removeId, []);
        }

        var excuse = await excuses.AddAsync(args.UserId, args.Request!, cancellationToken);
        return new ProtonActionDone("Excused the hours.", "hour_excuse", excuse.Id, []);
    }
}

public enum ProtonDeleteKind
{
    Requirement,
    Meeting,
    Client,
    /// <summary>A Design project's file, by its item id.</summary>
    ProjectFile,
}

public sealed record DeleteRecordArgs(ProtonDeleteKind Kind, long Id, long? ProjectId);

public sealed record DeleteRecordInput : ProtonActionInput
{
    [Description("requirement, meeting, client or project_file.")]
    public required ProtonDeleteKind Kind { get; init; }

    [Description("The requirement, meeting or client; a project file's item_id.")]
    public required long Id { get; init; }

    [Description("The project, for a requirement, a project file or a meeting on a project (leave it out for a general meeting).")]
    public long? ProjectId { get; init; }
}

/// <summary>
/// Deletes a requirement, a meeting, a client no project uses, or a project file, through its DELETE endpoint once
/// confirmed. It can't be undone (a file the client has can be brought back until the portal is published again), so
/// the user checks the project's (or the client's) name on the card.
/// </summary>
public sealed class ProposeDeleteRecordTool(
    IProjectService projects, IRequirementService requirements, IMeetingService meetings, IClientService clients, IPortalContentService files)
    : ProtonActionTool<DeleteRecordInput, DeleteRecordArgs>
{
    public override string Name => "propose_delete";

    public override string Description =>
        "Propose deleting a requirement, a meeting, a client no project uses (archive a client instead when it has " +
        "history), or a Design project's file. It can't be undone; the user checks the project's or client's name on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // each kind's own endpoint is checked as well
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<RequirementsController>(nameof(RequirementsController.Delete));

    private static readonly IReadOnlyDictionary<ProtonDeleteKind, ProtonEndpoint> Kinds = new Dictionary<ProtonDeleteKind, ProtonEndpoint>
    {
        [ProtonDeleteKind.Requirement] = ProtonEndpoint.OfWrite<RequirementsController>(nameof(RequirementsController.Delete)),
        [ProtonDeleteKind.Meeting] = ProtonEndpoint.OfWrite<MeetingsController>(nameof(MeetingsController.Delete)),
        [ProtonDeleteKind.Client] = ProtonEndpoint.OfWrite<ClientsController>(nameof(ClientsController.Delete)),
        [ProtonDeleteKind.ProjectFile] = ProtonEndpoint.OfWrite<ProjectFilesController>(nameof(ProjectFilesController.Delete)),
    };

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints { get; } = Kinds.Values.ToList();

    protected override ProtonEndpoint StepOf(DeleteRecordArgs args) => Kinds[args.Kind];

    protected override async Task<(DeleteRecordArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        DeleteRecordInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await context.RequireAsync(Kinds[input.Kind]);
        switch (input.Kind)
        {
            case ProtonDeleteKind.Client:
                var client = await clients.GetAsync(input.Id, cancellationToken);
                if (client.ProjectCount > 0)
                {
                    throw new ProtonToolInputException($"{client.DisplayName} has {client.ProjectCount} project(s): archive it instead.");
                }

                return (new DeleteRecordArgs(input.Kind, client.Id, null),
                    new ProtonPreview($"Delete the client {client.DisplayName}", [new ProtonChange("Client", client.DisplayName, "deleted")],
                        "Its contacts go with it.", Confirm: ProtonConfirm.Typed, Phrase: client.DisplayName, Irreversible: true),
                    ClientText.Ref(client));
            case ProtonDeleteKind.ProjectFile:
            {
                var project = await projects.GetAsync(input.ProjectId ?? throw new ProtonToolInputException("Give the project."), cancellationToken);
                var file = await FileText.FindAsync(files, project.Id, input.Id, cancellationToken);
                if (file.Removed)
                {
                    throw new ProtonToolInputException($"{file.Title} is already deleted.");
                }

                var clientHasIt = file.ClientState is not null;
                return (new DeleteRecordArgs(input.Kind, file.Id, project.Id),
                    new ProtonPreview($"Delete a file of {project.Title}", [new ProtonChange("File", $"{file.Title} ({file.File.Name})", "deleted")],
                        clientHasIt ? "The client still has it until the portal is published again, and it can be brought back until then." : null,
                        Confirm: ProtonConfirm.Typed, Phrase: project.Title, Irreversible: !clientHasIt),
                    ProjectText.Ref(project));
            }
            case ProtonDeleteKind.Requirement:
            {
                var project = await projects.GetAsync(input.ProjectId ?? throw new ProtonToolInputException("Give the project."), cancellationToken);
                var requirement = await RequirementText.FindAsync(requirements, project.Id, input.Id, cancellationToken);
                return (new DeleteRecordArgs(input.Kind, requirement.Id, project.Id),
                    new ProtonPreview($"Delete a requirement of {project.Title}", [new ProtonChange("Requirement", ProtonText.Cut(requirement.Text, 200), "deleted")],
                        Confirm: ProtonConfirm.Typed, Phrase: project.Title, Irreversible: true),
                    ProjectText.Ref(project));
            }
            default:
            {
                var project = input.ProjectId is { } projectId ? await projects.GetAsync(projectId, cancellationToken) : null;
                var meeting = await MeetingText.FindAsync(meetings, project?.Id, input.Id, cancellationToken);
                // a general meeting has no project: its topic is typed instead, or the words below when it has none
                return (new DeleteRecordArgs(input.Kind, meeting.Id, project?.Id),
                    new ProtonPreview(project is null ? "Delete a general meeting" : $"Delete a meeting of {project.Title}",
                        [new ProtonChange("Meeting", $"{meeting.Topic ?? "Meeting"}, {ProjectText.Date(DateOnly.FromDateTime(meeting.StartsAt))}", "deleted")],
                        project is null && meeting.Attendees.Count > 0 ? $"It is taken off the calendar of {meeting.Attendees.Count} people." : null,
                        Confirm: ProtonConfirm.Typed, Phrase: project?.Title ?? meeting.Topic ?? "delete the meeting", Irreversible: true),
                    project is null ? null : ProjectText.Ref(project));
            }
        }
    }

    // the list or tab it was removed from
    protected override ProtonResultPlace PlaceOf(DeleteRecordArgs args, ProtonActionDone done)
        => CompanyPlaces.DeletedFrom(args);

    protected override object? RequestOf(DeleteRecordArgs args) => null;

    protected override async Task<ProtonActionDone> ExecuteAsync(DeleteRecordArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await context.RequireAsync(Kinds[args.Kind]);
        switch (args.Kind)
        {
            case ProtonDeleteKind.Client:
                await clients.DeleteAsync(args.Id, cancellationToken);
                return new ProtonActionDone("Deleted the client.", "client", args.Id, []);
            case ProtonDeleteKind.Requirement:
                await requirements.DeleteAsync(args.ProjectId!.Value, args.Id, cancellationToken);
                return new ProtonActionDone("Deleted the requirement.", "requirement", args.Id, []);
            case ProtonDeleteKind.ProjectFile:
                await files.DeleteItemAsync(args.ProjectId!.Value, args.Id, cancellationToken);
                return new ProtonActionDone("Deleted the file.", "project_file", args.Id, []);
            default:
                await meetings.DeleteAsync(args.Id, cancellationToken);
                return new ProtonActionDone("Deleted the meeting.", "meeting", args.Id, []);
        }
    }
}

internal static class PayRulesText
{
    private static readonly string[] Names = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static int Minute(string time)
        => TimeOnly.TryParseExact(time.Trim(), "H:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)
            ? t.Hour * 60 + t.Minute
            : throw new ProtonToolInputException("Times are HH:mm, for example 09:00.");

    public static string Day(int weekday) => weekday is >= 0 and <= 6 ? Names[weekday] : throw new ProtonToolInputException("Weekdays are 0 (Sunday) to 6 (Saturday).");

    public static string Days(IEnumerable<int> days) => string.Join(", ", days.Order().Select(Day));

    public static string Hours(int start, int end) => $"{start / 60:00}:{start % 60:00}–{end / 60:00}:{end % 60:00}";
}
