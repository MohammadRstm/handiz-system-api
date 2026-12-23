using ID_Indetails.api.DTO.Request.Employees;
using ID_Indetails.api.DTO.Request.Permissions;
using ID_Indetails.api.DTO.Request.BoardLayouts;
using ID_Indetails.api.DTO.Request.Notifications;
using ID_Indetails.api.DTO.Request.TimeOff;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// People, access and the user's own things: a person's change shows on their page; an invitee in the people list;
/// the user's own profile, settings and dashboard where each lives; time off on its page.
/// </summary>
public sealed class PeopleResultPlaceCases : IResultPlaceCases
{
    private static readonly ProtonResultPlace CompanyPeople = new ProtonResultPlace.Surface(
        new OpenSurfaceInput { Surface = ProtonSurface.CompanyOverviewTab, Tab = ProtonCompanyTab.People });

    private static readonly ProtonResultPlace GeneralSettings = new ProtonResultPlace.Surface(
        new OpenSurfaceInput { Surface = ProtonSurface.SettingsSection, Section = ProtonSettingsSection.General });

    private static readonly ProtonResultPlace OwnProfile = ProtonResultPlace.Either(
        ProtonResultPlace.OnPage(ProtonPage.MyProfile), ProtonResultPlace.OnPage(ProtonPage.CompanyProfile));

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_update_employee", new UpdateEmployeeArgs(5, new UpdateEmployeeRequest(), new UpdateEmployeeRequest()),
            Done("person", 5, Person(5)), ProtonResultPlace.Of(ProtonRefType.Person, 5)),
        new("propose_deactivate_employee", new AccessArgs(5, ProtonAccessChange.Deactivate, null, null),
            Done("person", 5, Person(5)), ProtonResultPlace.Of(ProtonRefType.Person, 5)),
        new("propose_reactivate_employee", new AccessArgs(5, ProtonAccessChange.Reactivate, null, null),
            Done("person", 5, Person(5)), ProtonResultPlace.Of(ProtonRefType.Person, 5)),
        new("propose_end_sessions", new AccessArgs(5, ProtonAccessChange.EndSessions, null, null),
            Done("person", 5, Person(5)), ProtonResultPlace.Of(ProtonRefType.Person, 5)),
        new("propose_employee_access", new PersonAccessArgs(ProtonPersonStep.ChangeRole, 5, "before", new ChangeRoleRequest(), null),
            Done("person", 5, Person(5)), ProtonResultPlace.Of(ProtonRefType.Person, 5)),
        new("propose_permissions", new PermissionsArgs(5, new UpdateUserPermissionsRequest { Changes = [] }, "before"),
            Done("person", 5, Person(5)), ProtonResultPlace.Of(ProtonRefType.Person, 5)),

        new("propose_invitation", new InvitationArgs(ProtonStaffInvitationStep.Create, null, "sara@example.com", DomainCodes.Design, 3, null),
            Done("invitation", 7, Person(7)),
            ProtonResultPlace.Either(ProtonResultPlace.OnPage(ProtonPage.People, DomainCodes.Design), CompanyPeople), "a Design employee"),
        new("propose_invitation", new InvitationArgs(ProtonStaffInvitationStep.Create, null, "omar@example.com", DomainCodes.Execution, null, null),
            Done("invitation", 8, Person(8, "execution")),
            ProtonResultPlace.Either(CompanyPeople, ProtonResultPlace.Of(ProtonRefType.Person, 8)), "an Execution employee"),
        new("propose_invitation", new InvitationArgs(ProtonStaffInvitationStep.Resend, 7, "sara@example.com", null, null, null),
            Done("invitation", 7, Person(7)), ProtonResultPlace.Of(ProtonRefType.Person, 7), "a resent link"),

        new("propose_remove_my_photo", new RemoveMyPhotoArgs(11), Done("person", 1), OwnProfile),
        new("propose_my_proton_suggestions", new MyProtonSuggestionsArgs(new MyProtonSuggestionsRequest { Enabled = true }, false),
            Done("person", 1), GeneralSettings),
        new("propose_my_proton_offers", new MyProtonOffersArgs(new MyProtonOffersRequest { Enabled = false }, true),
            Done("person", 1), GeneralSettings),
        new("propose_notification_settings", new NotificationSettingsArgs(new SaveNotificationSettingsRequest(), "before"),
            Done("notification_settings", 1), new ProtonResultPlace.Nowhere("Push settings (quiet hours and muted categories) are kept in the phone app: the web app has no page for them.")),
        new("propose_remove_device", new RemoveDeviceArgs(4), Done("device", 4),
            new ProtonResultPlace.Nowhere("A person's signed-in phones are listed only in the phone app: the web app has no page for them.")),
        new("propose_update_my_profile", new UpdateMyProfileArgs(new UpdateMyProfileRequest(), new UpdateMyProfileRequest()),
            Done("person", 1), OwnProfile),

        new("propose_arrange_board", new ArrangeBoardArgs(BoardKeys.DesignOverview, null, null), Done("board_layout", 0),
            ProtonResultPlace.OnPage(ProtonPage.Dashboard, DomainCodes.Design), "Design's dashboard"),
        new("propose_arrange_board", new ArrangeBoardArgs(BoardKeys.ExecutionOverview, null, null), Done("board_layout", 0),
            ProtonResultPlace.OnPage(ProtonPage.Dashboard, DomainCodes.Execution), "Execution's dashboard"),
        new("propose_arrange_board", new ArrangeBoardArgs(BoardKeys.CompanyOverview, null, null), Done("board_layout", 0),
            ProtonResultPlace.OnPage(ProtonPage.CompanyOverview), "the company overview"),

        new("propose_my_time_off", new MyTimeOffArgs(ProtonMyTimeOffStep.Ask, new AskTimeOffRequest(), null),
            Done("time_off", 2), ProtonResultPlace.OnPage(ProtonPage.MyTimeOff, DomainCodes.Design), "asking"),
        new("propose_my_time_off", new MyTimeOffArgs(ProtonMyTimeOffStep.Withdraw, null, 2),
            Done("time_off", 2), ProtonResultPlace.OnPage(ProtonPage.MyTimeOff, DomainCodes.Design), "withdrawing"),
        new("propose_time_off_decision", new TimeOffDecisionArgs(ProtonTimeOffStep.Approve, 2, "before", null, null, null, null),
            Done("time_off", 2, Person(5)), ProtonResultPlace.OnPage(ProtonPage.TimeOff), "approving"),
        new("propose_time_off_decision", new TimeOffDecisionArgs(ProtonTimeOffStep.Record, null, null, null, null, null, new RecordStaffTimeOffRequest()),
            Done("time_off", 3), ProtonResultPlace.OnPage(ProtonPage.TimeOff), "recording for staff"),
    ];
}
