using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Notifications;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Messaging.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record FindRecipientInput
{
    [Description("Part of the person's, department's or chat group's name, as the user said it.")]
    public required string Text { get; init; }
}

/// <param name="Kind">person, team or group (a chat group the user is in).</param>
/// <param name="Detail">What tells people of the same name apart: role, position, team and business.</param>
public sealed record RecipientRow(string Kind, long Id, string Name, string Detail);

/// <summary>
/// Who the user may message, by name: the people their chat lists as contacts and the team chats and chat groups they are in, read
/// as the user through the messaging service. Not the employee directory: someone listed there may be out of reach.
/// </summary>
public sealed class FindRecipientTool(IMessagingService messaging) : ProtonReadTool<FindRecipientInput>
{
    private const int Max = 8;

    public override string Name => "find_recipient";

    public override string Description =>
        "Find someone the user can message, or a department chat or chat group they are in, by name, before opening a chat or drafting a " +
        "message. Several matches: let the user pick with offer_choices.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<MessagesController>(nameof(MessagesController.Contacts));

    protected override ProtonShown ShownOf(FindRecipientInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Nowhere("a search for who to write to");

    protected override async Task<ProtonToolOutput> RunAsync(FindRecipientInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var text = input.Text.Trim();
        if (text.Length < 2)
        {
            throw new ProtonToolInputException("Give at least two letters of the name.");
        }

        bool Matches(string name) => name.Contains(text, StringComparison.OrdinalIgnoreCase);
        var people = (await messaging.ContactsAsync(cancellationToken))
            .Where(c => Matches(c.Name))
            .Select(c => new RecipientRow("person", c.Id, c.Name,
                string.Join(", ", new[] { c.Role.Replace('_', ' '), c.Position, c.Team?.Name, c.Domain }.Where(s => !string.IsNullOrWhiteSpace(s)))));
        var conversations = await messaging.ConversationsAsync(cancellationToken);
        var teams = conversations
            .Select(c => c.Team)
            .OfType<DTO.Response.Messaging.ChatTeamResponse>()
            .Where(t => Matches(t.Name))
            .Select(t => new RecipientRow("team", t.Id, t.Name, $"team chat, {t.Domain}"));
        var groups = conversations
            .Select(c => c.Group)
            .OfType<DTO.Response.Messaging.ChatGroupResponse>()
            .Where(g => Matches(g.Name))
            .Select(g => new RecipientRow("group", g.Id, g.Name, $"chat group, {g.MemberCount} people"));
        var rows = people.Concat(teams).Concat(groups)
            .OrderBy(r => r.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Take(Max)
            .ToList();
        // a chat group is no record Proton can link to
        return new ProtonToolOutput(rows, rows
            .Where(r => r.Kind != "group")
            .Select(r => new ProtonRef(r.Kind == "team" ? ProtonRefType.Team : ProtonRefType.Person, r.Id, r.Name))
            .ToList());
    }
}

public sealed record InboxInput;

/// <param name="LastActivity">When the last message came, company time; never what it said.</param>
public sealed record InboxRow(string Kind, long Id, string Name, int Unread, bool MentionsYou, string? LastActivity);

/// <summary>The user's chats as the header lists them: who, how many unread, a mention, when. No message is read.</summary>
public sealed class GetMyInboxTool(IMessagingService messaging, IClock clock) : ProtonReadTool<InboxInput>
{
    public override string Name => "get_my_inbox";

    public override string Description =>
        "The user's own chats: who, which department or which chat group, unread messages, whether one mentions them, and when the last came. " +
        "You can't read what messages say; open the chat for the user instead.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<MessagesController>(nameof(MessagesController.Conversations));

    protected override ProtonShown ShownOf(InboxInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.Messages));

    protected override async Task<ProtonToolOutput> RunAsync(InboxInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var rows = (await messaging.ConversationsAsync(cancellationToken))
            .Select(c => c.Team is { } team
                ? new InboxRow("team", team.Id, team.Name, c.Unread, c.UnreadMention, clock.Local(c.LastMessage?.CreatedAt))
                : c.Person is { } person
                    ? new InboxRow("person", person.Id, person.Name, c.Unread, c.UnreadMention, clock.Local(c.LastMessage?.CreatedAt))
                    : c.Group is { } group
                        ? new InboxRow("group", group.Id, group.Name, c.Unread, c.UnreadMention, clock.Local(c.LastMessage?.CreatedAt))
                        : new InboxRow("announcements", 0, "Announcements", c.Unread, false, clock.Local(c.LastMessage?.CreatedAt)))
            .OrderByDescending(r => r.Unread > 0)
            .ThenByDescending(r => r.LastActivity)
            .Take(20)
            .ToList();
        // Announcements and chat groups are no records Proton can open
        return new ProtonToolOutput(rows, rows
            .Where(r => r.Kind is not ("announcements" or "group"))
            .Select(r => new ProtonRef(r.Kind == "team" ? ProtonRefType.Team : ProtonRefType.Person, r.Id, r.Name))
            .ToList());
    }
}

public sealed record NotificationsInput
{
    [Description("Only the unread ones. Default true.")]
    public bool? UnreadOnly { get; init; }
}

/// <param name="Id">What propose_mark_notifications_read takes.</param>
/// <param name="What">The kind of notification in words ("requirement assigned").</param>
/// <param name="BlockedChangeId">On a "change blocked" or "log department blocked" notification: the refused change waiting for a decision (propose_blocked_change).</param>
/// <param name="Subject">What it is about besides its project ("invoice", "payment", "boq", "time_off", "client"...), with its id in <paramref name="SubjectId"/>. Never pay: a salary advance or a held pay change has none.</param>
public sealed record NotificationRow(
    long Id, string What, string? From, ProtonNamed? Project, int Count, string When, bool Read, long? BlockedChangeId = null,
    string? Subject = null, long? SubjectId = null);

/// <summary>The user's own notifications, newest first: what happened, who did it, and on which project.</summary>
public sealed class GetMyNotificationsTool(INotificationService notifications, IClock clock) : ProtonReadTool<NotificationsInput>
{
    public override string Name => "get_my_notifications";

    public override string Description => "The user's own notifications, newest first: what happened, who did it, on which project, what " +
        "it is about, and when. open_page notifications with notification_id opens what one is about, as clicking it would.";

    /// <summary>
    /// Subjects Proton is never given: pay (a salary advance, a held pay change) and the blocked changes, which come as
    /// <see cref="NotificationRow.BlockedChangeId"/> only on the kinds Proton may decide.
    /// </summary>
    private static readonly HashSet<string> HiddenSubjects = ["salary_advance", "blocked_change"];

    private static bool ShowsSubject(NotificationResponse n) =>
        n.SubjectType is { } subject && !HiddenSubjects.Contains(subject)
        && !n.Kind.StartsWith("salary_advance", StringComparison.Ordinal) && n.Kind is not (NotificationKinds.PayChangeHeld or NotificationKinds.PayChanged);

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override ProtonShown ShownOf(NotificationsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.Notifications));

    protected override async Task<ProtonToolOutput> RunAsync(NotificationsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var page = await notifications.ListAsync(new NotificationListQuery { UnreadOnly = input.UnreadOnly ?? true, PageSize = 15 }, cancellationToken);
        var rows = page.Items
            .Select(n => new NotificationRow(
                n.Id,
                n.Kind.Replace('_', ' ').Replace('.', ' '),
                n.Actor?.Name,
                n.Project is { } p ? new ProtonNamed(p.Id, p.Title) : null,
                n.Count,
                clock.Local(n.CreatedAt),
                n.ReadAt is not null,
                n.Kind is NotificationKinds.ChangeBlocked or NotificationKinds.LogDepartmentBlocked && n.SubjectType == "blocked_change" ? n.SubjectId : null,
                ShowsSubject(n) ? n.SubjectType : null,
                ShowsSubject(n) ? n.SubjectId : null))
            .ToList();
        var refs = page.Items.Where(n => n.Project is not null)
            .Select(n => new ProtonRef(ProtonRefType.Project, n.Project!.Id, n.Project.Title, n.Project.Domain))
            .DistinctBy(r => r.Id)
            .ToList();
        return new ProtonToolOutput(rows, refs);
    }
}
