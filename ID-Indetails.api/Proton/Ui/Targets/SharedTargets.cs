using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Messaging.Abstraction;
using ID_Indetails.api.Services.Portal.Abstraction;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// What every area shares: the person's own pages, settings, notifications, chats, help and Proton's own pages, and a
/// Design project's files and client portal windows.
/// </summary>
public static class SharedTargets
{
    public static readonly ProtonTargetArea Area = new(
        "Everywhere",
        "every area has these, the service areas too",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.Settings] = new("settings", "this area's settings page; one section is open_surface settings_section", null) { Everywhere = true },
            [ProtonPage.Notifications] = new("notifications", "the user's notifications; notification_id opens what one is about", null) { Everywhere = true },
            [ProtonPage.Messages] = new("messages", "the list of all the user's chats, not one chat; one chat is open_surface message_person, message_team or message_group", null)
            {
                Everywhere = true,
            },
            [ProtonPage.Help] = new("help", "how to do things in the app, optionally on a topic", null) { Everywhere = true },
            [ProtonPage.Assistant] = new("your chats with Proton", "the user's saved chats with you on a full page, not Proton's cost", null) { Everywhere = true },
            [ProtonPage.ProtonChanges] = new("what Proton changed", "what you changed for the user, with Undo",
                ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.Changes))) { Everywhere = true },
            [ProtonPage.ProtonFollowUps] = new("what Proton keeps track of", "the list of the user's promises, waits, reminders and set changes you keep",
                ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.FollowUps))) { Everywhere = true },
            // the app's own page, outside every area
            [ProtonPage.ChangePassword] = new("the change password page", "where the user changes their own password", null, Company: true),
            [ProtonPage.Launcher] = new("the start page", "the area picker, for people with several areas", null, Company: true),
            [ProtonPage.CompanyProfile] = new("your profile", "an admin's or super admin's own profile, not an employee's (my_profile)", null, Company: true),
            // the person's own page: their route decides who has it (employees)
            [ProtonPage.MyProfile] = new("your profile", "an employee's own profile, without their pay; not an admin's", null) { EmployeeOnly = true },
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            [ProtonSurface.MessagePerson] = new("a chat", "a direct chat with one person (id: the person)", null, ProtonRefType.Person) { Everywhere = true },
            [ProtonSurface.MessageTeam] = new("the department chat", "a department's (team's) chat, not a hand-picked group (id from find_recipient)",
                null, ProtonRefType.Team) { Everywhere = true },
            // chats everyone has: a chat group the user is in, and the announcements
            [ProtonSurface.MessageGroup] = new("the chat group", "a custom, hand-picked chat group the user is in, not a department (item_id from find_recipient)",
                ProtonRecords.Chats) { Everywhere = true },
            [ProtonSurface.Announcements] = new("the announcements", "the announcements everyone in the company reads", ProtonRecords.Chats) { Everywhere = true },
            [ProtonSurface.NewChatGroup] = new("the new chat group form", "make a new chat group and pick its people",
                ProtonEndpoint.OfWrite<MessagesController>(nameof(MessagesController.CreateGroup))) { Everywhere = true },
            [ProtonSurface.AllChatGroups] = new("every chat group", "every chat group, for those who manage them",
                ProtonEndpoint.Of<MessagesController>(nameof(MessagesController.Groups))) { Everywhere = true },
            [ProtonSurface.ManageChatGroup] = new("the chat group's settings", "rename a chat group, its people or picture (item_id from find_recipient)",
                ProtonEndpoint.OfWrite<MessagesController>(nameof(MessagesController.RenameGroup))) { Everywhere = true },
            // opening it sends nothing; filling it is for a turn the user typed (fill_form's TypedOnly)
            [ProtonSurface.ReportBug] = new("the Contact the developer form", "Contact the developer: report a problem or ask for something", null)
            {
                Everywhere = true,
            },
            [ProtonSurface.SettingsSection] = new("settings", "one section of a settings page, when the user names the section; not the company settings page (company_settings); a business's admins manage departments here (teams)", null) { Everywhere = true },
            // everyone may read their own permissions and change their own name, phone and picture
            [ProtonSurface.MyAccess] = new("your permissions", "the user's own permissions, each explained", null) { Everywhere = true },
            [ProtonSurface.EditMyProfile] = new("your profile form", "the user's own profile form: name, phone and picture, never pay", null) { Everywhere = true },
            // a project's files and client portal (Design client projects)
            [ProtonSurface.FileComments] = new("the file's comments", "the staff's comments on one of a Design project's files (item_id), not the client's thread",
                ProtonPortalTab.Files, ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.ViewProjectFile] = new("the file", "one of a Design project's files to look at: a PDF, drawing, picture or video (item_id)",
                ProtonPortalTab.Files, ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.RenameProjectFile] = new("the rename file window", "rename one of a Design project's files (item_id)",
                ProtonEndpoint.OfWrite<ProjectFilesController>(nameof(ProjectFilesController.Update)), ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.PortalDiscussion] = new("the discussion with the client", "a Design project's chat with its client, optionally one file's client thread",
                null, ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.PortalPreview] = new("the client's view of the portal draft", "the client portal draft as the client will see it",
                ProtonEndpoint.Of<ProjectPortalContentController>(nameof(ProjectPortalContentController.Preview)), ProtonRefType.Project, DomainCodes.Design),
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.Team] = new("department chat", "a department's chat", ProtonRecords.Chats, IdsFrom: "find_recipient"),
        });
}

/// <summary>
/// The item the windows every area has open on, checked as their pages check it: a chat group to manage is one that
/// exists and the user may manage, and a file to rename is one of the project's the user may edit.
/// </summary>
public sealed class SharedSurfaceRules(IMessagingService messaging, IPortalContentService files) : IProtonSurfaceRules
{
    public bool Checks(ProtonSurface surface) => surface is ProtonSurface.ManageChatGroup or ProtonSurface.RenameProjectFile;

    public async Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (input.Surface)
        {
            case ProtonSurface.ManageChatGroup:
                if (!context.Access.Has(PermissionCodes.MessageManageGroups))
                {
                    throw new Exceptions.Base.ForbiddenException(ErrorCodes.Forbidden, "This user isn't allowed to see that.");
                }

                var group = input.ItemId ?? throw new ProtonToolInputException("Which chat group? Give its id from find_recipient.");
                return (await messaging.GroupsAsync(cancellationToken)).Any(g => g.Id == group)
                    ? group
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.RenameProjectFile:
                var item = input.ItemId ?? throw new ProtonToolInputException("Which file? Give its item id from the project's files.");
                var found = (await files.GetAsync(record!.Id, cancellationToken)).Items.FirstOrDefault(i => i.Id == item && !i.Removed)
                    ?? throw new Exceptions.Base.NotFoundException("Not found.");
                return found.CanEdit ? item : throw new ProtonToolInputException("This user can't rename that file: only its uploader or those who manage project files can.");
            default:
                return null;
        }
    }
}
