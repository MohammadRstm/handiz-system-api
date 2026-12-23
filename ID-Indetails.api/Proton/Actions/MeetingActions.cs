using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Meetings;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Meetings;
using ID_Indetails.api.DTO.Response.Employees;
using ID_Indetails.api.DTO.Response.Meetings;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Meetings.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="Before">The meeting as it was when proposed, for an update: if it changed since, the update is refused.</param>
/// <param name="ProjectId">Null for a general meeting, on no project.</param>
/// <param name="WasAttendees">An update that replaces who is invited: the people invited when proposed, for the same check.</param>
public sealed record MeetingArgs(long? ProjectId, long? MeetingId, SaveMeetingRequest Request, SaveMeetingRequest? Before, string? WasAttendees = null);

public sealed record ScheduleMeetingInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("The day, in the company's time zone.")]
    public required DateOnly Day { get; init; }

    [Description("Start time, HH:mm (24-hour), in the company's time zone.")]
    public required string Start { get; init; }

    [Description("Length in minutes. Default 60.")]
    public int? Minutes { get; init; }

    public string? Topic { get; init; }

    public string? Description { get; init; }

    [Description("People to invite, besides the user (ids from find), each someone who sees the project. They are told in the app and reminded 10 minutes before. Leave out to invite nobody: everyone on the project still sees it.")]
    public IReadOnlyList<long>? InviteeIds { get; init; }
}

/// <summary>Sets a meeting on a project, through POST /api/projects/{id}/meetings once confirmed.</summary>
public sealed class ProposeScheduleMeetingTool(IProjectService projects, IMeetingService meetings, IClock clock)
    : ProtonActionTool<ScheduleMeetingInput, MeetingArgs>
{
    public override string Name => "propose_schedule_meeting";

    public override string Description =>
        "Propose setting a meeting on a project's calendar (a time slot in the app, no invitation is emailed), optionally " +
        "inviting people who see the project. Times are the company's. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    protected override string? OpensLabel(MeetingArgs args, ProtonRef? target) => MeetingText.OpensLabel(target);

    protected override ProtonResultPlace PlaceOf(MeetingArgs args, ProtonActionDone done) => MeetingText.PlaceOf(done);

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<MeetingsController>(nameof(MeetingsController.Create));

    protected override async Task<(MeetingArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ScheduleMeetingInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        MeetingRules.CheckProject(project.Status).ThrowIfDenied();
        var times = MeetingText.RequestOf(clock, input.Day, input.Start, input.Minutes ?? 60, MeetingText.Clean(input.Topic), MeetingText.Clean(input.Description));
        MeetingText.CheckTimes(clock, times);
        var invitees = await MeetingText.InviteesAsync(meetings, project.Id, input.InviteeIds, context.Access.UserId, cancellationToken);
        var request = times with { AttendeeIds = invitees.Select(p => p.Id).ToList() };

        var changes = new List<ProtonChange>
        {
            new("When", null, MeetingText.When(clock, request)),
            new("Topic", null, request.Topic ?? "none"),
        };
        if (invitees.Count > 0)
        {
            changes.Add(new ProtonChange("Invited", null, string.Join(", ", invitees.Select(p => p.Name))));
        }

        if (request.Description is not null)
        {
            changes.Add(new ProtonChange("Description", null, ProtonText.Cut(request.Description, 200)!));
        }

        return (new MeetingArgs(project.Id, null, request, null), new ProtonPreview($"Set a meeting for {project.Title}", changes), ProjectText.Ref(project));
    }

    protected override object RequestOf(MeetingArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(MeetingArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var meeting = await meetings.CreateAsync(args.ProjectId!.Value, args.Request, cancellationToken);
        return await MeetingText.DoneAsync(projects, args.ProjectId, $"Set the meeting for {MeetingText.When(clock, args.Request)}.", meeting.Id, cancellationToken);
    }
}

public sealed record UpdateMeetingInput : ProtonActionInput
{
    [Description("The project the meeting is on. Leave out for a general meeting (on no project).")]
    public long? ProjectId { get; init; }

    [Description("From list_meetings.")]
    public required long MeetingId { get; init; }

    [Description("A new day, in the company's time zone.")]
    public DateOnly? Day { get; init; }

    [Description("A new start time, HH:mm.")]
    public string? Start { get; init; }

    [Description("A new length in minutes.")]
    public int? Minutes { get; init; }

    public string? Topic { get; init; }

    public string? Description { get; init; }

    [Description("Who is invited from now on, replacing those invited now, besides the user (ids from find). A project meeting: each someone who sees the project, or an empty list for nobody. A general meeting: at least one active person. Leave out to keep them.")]
    public IReadOnlyList<long>? InviteeIds { get; init; }
}

/// <summary>Moves, resizes, renames or changes who is invited to a meeting, through PUT /api/meetings/{id} once confirmed.</summary>
public sealed class ProposeUpdateMeetingTool(IProjectService projects, IMeetingService meetings, IEmployeeService employees, IClock clock)
    : ProtonActionTool<UpdateMeetingInput, MeetingArgs>
{
    public override string Name => "propose_update_meeting";

    public override string Description =>
        "Propose moving a meeting to another day or time, changing its length, renaming it, or changing who is invited " +
        "(the people the user named, replacing those invited now), on a project or a general meeting (use list_meetings for " +
        "its id). Those added and those taken off are told in the app. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    protected override string? OpensLabel(MeetingArgs args, ProtonRef? target) => MeetingText.OpensLabel(target);

    protected override ProtonResultPlace PlaceOf(MeetingArgs args, ProtonActionDone done) => MeetingText.PlaceOf(done);

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<MeetingsController>(nameof(MeetingsController.Update));

    protected override async Task<(MeetingArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        UpdateMeetingInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = input.ProjectId is { } projectId ? await projects.GetAsync(projectId, cancellationToken) : null;
        var current = await MeetingText.FindAsync(meetings, project?.Id, input.MeetingId, cancellationToken);
        MeetingRules.CheckChange(
            context.Access.Permissions.Contains(PermissionCodes.MeetingManage), context.Access.Permissions.Contains(PermissionCodes.MeetingCreate),
            current.CreatedBy?.Id, context.Access.UserId).ThrowIfDenied();
        if (project is not null)
        {
            MeetingRules.CheckProject(project.Status).ThrowIfDenied();
        }

        var before = MeetingText.RequestOf(current);
        var start = clock.ToCompanyTime(current.StartsAt);
        var after = MeetingText.RequestOf(
            clock,
            input.Day ?? DateOnly.FromDateTime(start),
            input.Start ?? start.ToString("HH:mm", CultureInfo.InvariantCulture),
            input.Minutes ?? current.Minutes,
            input.Topic is null ? before.Topic : MeetingText.Clean(input.Topic),
            input.Description is null ? before.Description : MeetingText.Clean(input.Description));
        MeetingText.CheckTimes(clock, after);

        var changes = new List<ProtonChange>();
        if (after.StartsAt != before.StartsAt || after.EndsAt != before.EndsAt)
        {
            changes.Add(new ProtonChange("When", MeetingText.When(clock, before), MeetingText.When(clock, after)));
        }

        if (after.Topic != before.Topic)
        {
            changes.Add(new ProtonChange("Topic", before.Topic ?? "none", after.Topic ?? "none"));
        }

        if (after.Description != before.Description)
        {
            changes.Add(new ProtonChange("Description", ProtonText.Cut(before.Description, 200) ?? "none", ProtonText.Cut(after.Description, 200) ?? "none"));
        }

        string? note = null;
        if (input.InviteeIds is { } ids)
        {
            var invited = await InvitedAsync(project?.Id, ids, context, cancellationToken);
            if (!invited.Ids.ToHashSet().SetEquals(current.Attendees.Select(a => a.Id)))
            {
                changes.Add(new ProtonChange(project is null ? "With" : "Invited", MeetingText.Names(current.Attendees.Select(a => a.Name)), MeetingText.Names(invited.Names)));
                after = after with { AttendeeIds = invited.Ids };
                note = "Those added are told in the app, and those taken off are told it no longer includes them; no invitation is emailed.";
            }
        }

        if (changes.Count == 0)
        {
            throw new ProtonToolInputException("Nothing would change: say what should be different.");
        }

        return (new MeetingArgs(project?.Id, current.Id, after, before, after.AttendeeIds is null ? null : MeetingText.Signature(current)),
            new ProtonPreview($"Change the meeting {current.Topic ?? MeetingText.When(clock, before)}", changes, note),
            project is null ? null : ProjectText.Ref(project));
    }

    /// <summary>The people to invite, besides the user: on a project, those who see it; for a general meeting, at least one active person.</summary>
    private async Task<(IReadOnlyList<long> Ids, IReadOnlyList<string> Names)> InvitedAsync(
        long? projectId, IReadOnlyList<long> ids, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (projectId is { } project)
        {
            var invitees = await MeetingText.InviteesAsync(meetings, project, ids, context.Access.UserId, cancellationToken);
            return (invitees.Select(p => p.Id).ToList(), invitees.Select(p => p.Name).ToList());
        }

        var chosen = ids.Distinct().Where(id => id != context.Access.UserId).ToList();
        if (chosen.Count == 0)
        {
            throw new ProtonToolInputException("A general meeting is with at least one person besides the user (ids from find).");
        }

        var names = new List<string>();
        foreach (var id in chosen)
        {
            // someone out of the user's reach reads as not found
            var person = await employees.GetAsync(id, cancellationToken);
            if (person.Status != UserStatus.Active)
            {
                throw new ProtonToolInputException($"{MeetingText.NameOf(person)} isn't active, so can't be invited.");
            }

            names.Add(MeetingText.NameOf(person));
        }

        return (chosen, names);
    }

    protected override object RequestOf(MeetingArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(MeetingArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await MeetingText.FindAsync(meetings, args.ProjectId, args.MeetingId!.Value, cancellationToken);
        if (MeetingText.RequestOf(current) != args.Before || (args.WasAttendees is not null && MeetingText.Signature(current) != args.WasAttendees))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The meeting changed since Proton proposed this. Ask again.");
        }

        var meeting = await meetings.UpdateAsync(current.Id, args.Request, cancellationToken);
        return await MeetingText.DoneAsync(projects, args.ProjectId, $"Updated the meeting: {MeetingText.When(clock, args.Request)}.", meeting.Id, cancellationToken);
    }
}

/// <param name="ProjectId">Null for a general meeting, on no project.</param>
/// <param name="Before">The notes when proposed: if they changed since, the change is refused.</param>
public sealed record MeetingNotesArgs(long? ProjectId, long MeetingId, SaveMeetingNotesRequest Request, string? Before);

public sealed record MeetingNotesInput : ProtonActionInput
{
    [Description("The project the meeting is on. Leave out for a general meeting (on no project).")]
    public long? ProjectId { get; init; }

    [Description("From list_meetings.")]
    public required long MeetingId { get; init; }

    [Description("The notes in full, replacing those there are now: what was discussed, what was decided, and what comes next and who does it. Only what the user told you or agreed to, in their words; nothing guessed. An empty string removes the notes.")]
    public required string Notes { get; init; }
}

/// <summary>Writes, changes or removes a meeting's notes, through PUT /api/meetings/{id}/notes once confirmed.</summary>
public sealed class ProposeMeetingNotesTool(IProjectService projects, IMeetingService meetings, IClock clock)
    : ProtonActionTool<MeetingNotesInput, MeetingNotesArgs>
{
    public override string Name => "propose_meeting_notes";

    public override string Description =>
        "Propose writing a meeting's notes after it, from what the user told you: what was discussed, what was decided, and " +
        "what comes next and who does it. They replace the notes it has (list_meetings shows them). Whoever set the meeting, " +
        "the people in it, or someone who manages meetings may write them. Nothing is saved until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    protected override string? OpensLabel(MeetingNotesArgs args, ProtonRef? target) => MeetingText.OpensLabel(target);

    protected override ProtonResultPlace PlaceOf(MeetingNotesArgs args, ProtonActionDone done) => MeetingText.PlaceOf(done);

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<MeetingsController>(nameof(MeetingsController.SaveNotes));

    protected override async Task<(MeetingNotesArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        MeetingNotesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = input.ProjectId is { } projectId ? await projects.GetAsync(projectId, cancellationToken) : null;
        var current = await MeetingText.FindAsync(meetings, project?.Id, input.MeetingId, cancellationToken);
        if (!current.CanWriteNotes)
        {
            throw new ProtonToolInputException("Only whoever set this meeting, the people in it, or someone who manages meetings can write its notes.");
        }

        if (project is not null)
        {
            MeetingRules.CheckProject(project.Status).ThrowIfDenied();
        }

        var notes = MeetingText.Clean(input.Notes);
        if (notes?.Length > MeetingRules.MaxNotesLength)
        {
            throw new ProtonToolInputException($"Notes are at most {MeetingRules.MaxNotesLength} characters: shorten them.");
        }

        if (notes == current.Notes)
        {
            throw new ProtonToolInputException(notes is null ? "The meeting has no notes to remove." : "The notes would stay the same.");
        }

        var name = current.Topic ?? MeetingText.When(clock, MeetingText.RequestOf(current));
        return (new MeetingNotesArgs(project?.Id, current.Id, new SaveMeetingNotesRequest { Notes = notes }, current.Notes),
            new ProtonPreview(
                notes is null ? $"Remove the notes of the meeting {name}" : $"Write the notes of the meeting {name}",
                [new ProtonChange("Notes", current.Notes, notes ?? "none")],
                "Everyone who sees the meeting reads its notes."),
            project is null ? null : ProjectText.Ref(project));
    }

    protected override object RequestOf(MeetingNotesArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(MeetingNotesArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await MeetingText.FindAsync(meetings, args.ProjectId, args.MeetingId, cancellationToken);
        if (current.Notes != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The meeting's notes changed since Proton proposed this. Ask again.");
        }

        var meeting = await meetings.SaveNotesAsync(current.Id, args.Request, cancellationToken);
        var name = meeting.Topic ?? MeetingText.When(clock, MeetingText.RequestOf(meeting));
        return await MeetingText.DoneAsync(
            projects, args.ProjectId, meeting.Notes is null ? $"Removed the notes of the meeting {name}." : $"Saved the notes of the meeting {name}.",
            meeting.Id, cancellationToken);
    }
}

/// <param name="Request">What the endpoint takes; its attendees are everyone chosen but the user.</param>
public sealed record GeneralMeetingArgs(SaveGeneralMeetingRequest Request);

public sealed record CreateGeneralMeetingInput : ProtonActionInput
{
    [Description("The day, in the company's time zone.")]
    public required DateOnly Day { get; init; }

    [Description("Start time, HH:mm (24-hour), in the company's time zone.")]
    public required string Start { get; init; }

    [Description("Length in minutes. Default 60.")]
    public int? Minutes { get; init; }

    public string? Topic { get; init; }

    public string? Description { get; init; }

    [Description("Who it is with, besides the user: at least one active person (ids from find).")]
    public required IReadOnlyList<long> AttendeeIds { get; init; }

    [Description("design or execution: whose meeting managers also see it. Leave out for the usual.")]
    public ProtonDomain? Domain { get; init; }
}

/// <summary>
/// Sets a meeting on no project, with the people chosen, through POST /api/meetings once confirmed. They are told in
/// the app (a notification); no invitation is emailed.
/// </summary>
public sealed class ProposeCreateGeneralMeetingTool(IEmployeeService employees, IMeetingService meetings, IClock clock)
    : ProtonActionTool<CreateGeneralMeetingInput, GeneralMeetingArgs>
{
    public override string Name => "propose_create_general_meeting";

    public override string Description =>
        "Propose setting a general meeting (on no project) with the people the user named (find for their ids): a day, a " +
        "start time and a length in the company's time zone. The people are told in the app; no invitation is emailed. " +
        "Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<MeetingsController>(nameof(MeetingsController.CreateGeneral));

    protected override async Task<(GeneralMeetingArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        CreateGeneralMeetingInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var times = MeetingText.RequestOf(clock, input.Day, input.Start, input.Minutes ?? 60, MeetingText.Clean(input.Topic), MeetingText.Clean(input.Description));
        MeetingText.CheckTimes(clock, times);

        var domain = input.Domain.Code();
        var meetingDomain = MeetingText.GeneralDomain(context.Access, domain);
        var invited = input.AttendeeIds.Distinct().Where(id => id != context.Access.UserId).ToList();
        if (invited.Count == 0)
        {
            throw new ProtonToolInputException("Choose who the meeting is with, besides the user (ids from find).");
        }

        var names = new List<string>();
        foreach (var id in invited)
        {
            // someone out of the user's reach reads as not found
            var person = await employees.GetAsync(id, cancellationToken);
            var name = MeetingText.NameOf(person);
            if (person.Status != UserStatus.Active)
            {
                throw new ProtonToolInputException($"{name} isn't active, so can't be invited.");
            }

            if (person.Domain is not null && meetingDomain is not null && person.Domain != meetingDomain)
            {
                throw new ProtonToolInputException($"{name} isn't in {meetingDomain}: choose people of the meeting's business.");
            }

            names.Add(name);
        }

        var changes = new List<ProtonChange>
        {
            new("When", null, MeetingText.When(clock, times)),
            new("With", null, string.Join(", ", names)),
            new("Topic", null, times.Topic ?? "none"),
        };
        if (times.Description is not null)
        {
            changes.Add(new ProtonChange("Description", null, ProtonText.Cut(times.Description, 200)!));
        }

        var request = new SaveGeneralMeetingRequest
        {
            StartsAt = times.StartsAt, EndsAt = times.EndsAt, Topic = times.Topic, Description = times.Description, Domain = domain, AttendeeIds = invited,
        };
        var told = names.Count == 1 ? names[0] + " is" : $"The {names.Count} people are";
        return (new GeneralMeetingArgs(request),
            new ProtonPreview("Set a general meeting", changes, $"{told} told in the app; no invitation is emailed.", Area: meetingDomain),
            null);
    }

    protected override object RequestOf(GeneralMeetingArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(GeneralMeetingArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var meeting = await meetings.CreateGeneralAsync(args.Request, cancellationToken);
        var when = MeetingText.When(clock, new SaveMeetingRequest { StartsAt = args.Request.StartsAt, EndsAt = args.Request.EndsAt });
        return new ProtonActionDone($"Set the meeting for {when}.", "meeting", meeting.Id, []);
    }

    // the Meetings page of the business it was set in, where the new meeting now is
    protected override ProtonResultPlace PlaceOf(GeneralMeetingArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.Meetings, args.Request.Domain);
}

/// <summary>Shared wording and lookups of the meeting actions.</summary>
internal static class MeetingText
{
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>A day and time in the company's time zone, as the meeting endpoint takes it (UTC).</summary>
    public static SaveMeetingRequest RequestOf(IClock clock, DateOnly day, string start, int minutes, string? topic, string? description)
    {
        if (!TimeOnly.TryParseExact(start.Trim(), "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            throw new ProtonToolInputException("The start time must be HH:mm, for example 14:30.");
        }

        if (minutes is < MeetingRules.MinMinutes or > 24 * 60)
        {
            throw new ProtonToolInputException($"A meeting lasts {MeetingRules.MinMinutes} minutes to a day.");
        }

        var startsAt = clock.FromCompanyTime(day, time.Hour * 60 + time.Minute);
        return new SaveMeetingRequest { StartsAt = startsAt, EndsAt = startsAt.AddMinutes(minutes), Topic = topic, Description = description };
    }

    public static SaveMeetingRequest RequestOf(MeetingResponse m)
        => new() { StartsAt = m.StartsAt, EndsAt = m.EndsAt, Topic = m.Topic, Description = m.Description };

    public static void CheckTimes(IClock clock, SaveMeetingRequest request)
        => MeetingRules.CheckTimes(request.StartsAt, request.EndsAt,
            DateOnly.FromDateTime(clock.ToCompanyTime(request.StartsAt)), DateOnly.FromDateTime(clock.ToCompanyTime(request.EndsAt.AddMinutes(-1)))).ThrowIfDenied();

    public static string When(IClock clock, SaveMeetingRequest request)
    {
        var start = clock.ToCompanyTime(request.StartsAt);
        var end = clock.ToCompanyTime(request.EndsAt);
        return $"{start.ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)}–{end.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>A meeting by its id: on its project, or, with no project, a general meeting the user may see.</summary>
    public static async Task<MeetingResponse> FindAsync(IMeetingService meetings, long? projectId, long meetingId, CancellationToken cancellationToken)
        => (projectId is { } project
                ? await meetings.ListForProjectAsync(project, cancellationToken)
                : (await meetings.ListAsync(new MeetingListQuery(), cancellationToken)).Where(m => m.Project is null).ToList())
            .FirstOrDefault(m => m.Id == meetingId)
            ?? throw new NotFoundException("Meeting not found.");

    public static string NameOf(EmployeeResponse person) => $"{person.FirstName} {person.LastName}".Trim();

    public static string Names(IEnumerable<string> names) => string.Join(", ", names) is { Length: > 0 } list ? list : "nobody";

    /// <summary>Who a meeting has, to tell whether that changed since a card.</summary>
    public static string Signature(MeetingResponse meeting) => string.Join(",", meeting.Attendees.Select(a => a.Id).Order());

    /// <summary>The people chosen but the user, each someone who sees the project (the meeting service's own list).</summary>
    public static async Task<IReadOnlyList<MeetingInviteeResponse>> InviteesAsync(
        IMeetingService meetings, long projectId, IReadOnlyList<long>? ids, long userId, CancellationToken cancellationToken)
    {
        var chosen = (ids ?? []).Distinct().Where(id => id != userId).ToList();
        if (chosen.Count == 0)
        {
            return [];
        }

        var invitable = (await meetings.InviteesAsync(projectId, cancellationToken)).ToDictionary(p => p.Id);
        return chosen.All(invitable.ContainsKey)
            ? chosen.Select(id => invitable[id]).ToList()
            : throw new ProtonToolInputException("Invite only people who can see this project (ids from find).");
    }

    /// <summary>
    /// The business a general meeting belongs to, as the meeting service decides: the one asked for (which the user must
    /// see), otherwise the whole company (null) for someone who sees it, or their own business.
    /// </summary>
    public static string? GeneralDomain(UserAccess access, string? asked)
    {
        if (asked is not null)
        {
            return access.CanSee(asked) ? asked : throw new NotFoundException("Domain not found.");
        }

        return access.Has(PermissionCodes.CompanyView)
            ? null
            : access.VisibleBusinesses.FirstOrDefault() ?? throw new ProtonToolInputException("Say which business the meeting is in: design or execution.");
    }

    /// <summary>A project's meetings tab; a general meeting, on no project, shows on the Meetings page.</summary>
    public static ProtonResultPlace PlaceOf(ProtonActionDone done) => done.Refs.Count > 0
        ? ProtonResultPlace.Of(done.Refs[0], ProtonProjectSection.Meetings)
        : ProtonResultPlace.OnPage(ProtonPage.Meetings);

    public static string? OpensLabel(ProtonRef? project) => project is null ? null : $"{project.Name}: meetings";

    /// <summary>A meeting change done: a project's lives on its meetings tab; a general meeting is on no project.</summary>
    public static async Task<ProtonActionDone> DoneAsync(IProjectService projects, long? projectId, string message, long meetingId, CancellationToken cancellationToken)
    {
        if (projectId is null)
        {
            return new ProtonActionDone(message, "meeting", meetingId, []);
        }

        var project = ProjectText.Ref(await projects.GetAsync(projectId.Value, cancellationToken));
        return new ProtonActionDone(message, "meeting", meetingId, [project]);
    }
}
