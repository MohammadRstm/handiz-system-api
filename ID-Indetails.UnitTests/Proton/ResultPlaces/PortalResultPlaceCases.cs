using ID_Indetails.api.DTO.Request.Portal;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// The client portal and project files: access and the discussion on the portal tab's own parts, the draft's pictures and
/// introduction on its first part, a file's changes on the files tab (in its section when known), a file's comments in
/// its comments window.
/// </summary>
public sealed class PortalResultPlaceCases : IResultPlaceCases
{
    private static ProtonResultPlace Portal(ProtonProjectPart part)
        => ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Portal, part);

    private static ProtonResultPlace Files(ProtonProjectPart? part = null)
        => ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Files, part);

    private static ProtonResultPlace Comments() => ProtonResultPlace.OnSurface(ProtonSurface.FileComments, 7, 21);

    private static ProtonResultPlace Thread(long file) => ProtonResultPlace.OnSurface(ProtonSurface.PortalDiscussion, 7, file);

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_portal_invitation", new PortalInvitationArgs(7, ProtonInvitationStep.Invite, "a@b.com", null, null),
            Done("project", 7), Portal(ProtonProjectPart.Access)),
        new("propose_portal_end_access", new PortalEndAccessArgs(7, ProtonEndAccessStep.EndAccess, "a@b.com", 3),
            Done("project", 7), Portal(ProtonProjectPart.Access)),
        new("propose_portal_heroes", new PortalHeroesArgs(7, ProtonHeroStep.Add, null, null, null, []),
            Done("project", 7), Portal(ProtonProjectPart.Presentation)),
        new("propose_portal_summary", new PortalSummaryArgs(7, null!, null),
            Done("project", 7), Portal(ProtonProjectPart.Presentation)),
        new("propose_discussion_post", new DiscussionPostArgs(7, new PortalMessageRequest { Body = "Hello" }, null),
            Done("portal_message", 4), Portal(ProtonProjectPart.Discussion), "a message"),
        new("propose_discussion_post", new DiscussionPostArgs(7, null, new PortalCommentRequest { ItemId = 21, Body = "Hello" }),
            Done("portal_comment", 4), Thread(21), "a comment on a file"),
        new("propose_discussion_change", new DiscussionChangeArgs(7, ProtonDiscussionKind.Message, ProtonDiscussionStep.Edit, 4, null, null, "old"),
            Done("portal_message", 4), Portal(ProtonProjectPart.Discussion), "a message"),
        new("propose_discussion_change", new DiscussionChangeArgs(7, ProtonDiscussionKind.Comment, ProtonDiscussionStep.Delete, 4, 21, null, "old"),
            Done("portal_comment", 4), Thread(21), "a comment on a file"),
        new("propose_mark_discussion_read", new DiscussionReadArgs(7, []),
            Done("project", 7), Portal(ProtonProjectPart.Discussion)),
        new("propose_rename_file", new RenameFileArgs(7, 21, null!, "Old"),
            Done("project_file", 21), Files()),
        new("propose_restore_file", new FileArgs(7, 21),
            Done("project_file", 21), Files()),
        new("propose_comment_on_file", new CommentFileArgs(7, 21, null!),
            Done("project_file_comment", 5), Comments()),
        new("propose_portal_step", new PortalStepArgs(7, ProtonPortalStep.Publish, null!),
            Done("project", 7), Portal(ProtonProjectPart.Presentation)),
        new("propose_reorder_files", new ReorderFilesArgs(7, PortalSection.Presentation, null!, []),
            Done("project", 7), Files(ProtonProjectPart.Presentation), "presentation"),
        new("propose_reorder_files", new ReorderFilesArgs(7, PortalSection.Model, null!, []),
            Done("project", 7), Files(ProtonProjectPart.Model), "model"),
        new("propose_reorder_files", new ReorderFilesArgs(7, PortalSection.Drawing, null!, []),
            Done("project", 7), Files(ProtonProjectPart.Drawing), "drawing"),
        new("propose_file_for_client", new ChooseForClientArgs(7, 21, null!, false),
            Done("project_file", 21), Files()),
        new("propose_edit_file_comment", new EditFileCommentArgs(7, 21, 5, null!, "old"),
            Done("project_file_comment", 5), Comments()),
        new("propose_set_comment_fixed", new FixCommentArgs(7, 21, 5, null!),
            Done("project_file_comment", 5), Comments()),
        new("propose_delete_file_comment", new DeleteFileCommentArgs(7, 21, 5, "old"),
            Done("project_file_comment", 5), Comments()),
    ];
}
