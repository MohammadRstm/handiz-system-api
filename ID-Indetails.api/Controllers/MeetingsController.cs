using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Meetings;
using ID_Indetails.api.DTO.Response.Meetings;
using ID_Indetails.api.Services.Meetings.Abstraction;
using Microsoft.AspNetCore.Mvc;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// Project meetings, and general meetings about no project. Meetings the caller can't see (another domain's, or a
/// general meeting not theirs) read as 404.
/// </summary>
[ApiController]
[Route("api")]
public sealed class MeetingsController(IMeetingService meetingService) : ControllerBase
{
    /// <summary>Meetings of every project the caller can see, and the general meetings they may see, earliest first.</summary>
    [HttpGet("meetings")]
    [HasPermission(PermissionCodes.ProjectView)]
    public Task<IReadOnlyList<MeetingResponse>> List([FromQuery] MeetingListQuery query, CancellationToken cancellationToken)
        => meetingService.ListAsync(query, cancellationToken);

    [HttpGet("projects/{projectId:long}/meetings")]
    [HasPermission(PermissionCodes.ProjectView)]
    public Task<IReadOnlyList<MeetingResponse>> ListForProject(long projectId, CancellationToken cancellationToken)
        => meetingService.ListForProjectAsync(projectId, cancellationToken);

    /// <summary>Who may be invited to the project's meetings: everyone who sees the project but the caller, by name.</summary>
    [HttpGet("projects/{projectId:long}/meetings/invitees")]
    [HasAnyPermission(PermissionCodes.MeetingCreate, PermissionCodes.MeetingManage)]
    public Task<IReadOnlyList<MeetingInviteeResponse>> Invitees(long projectId, CancellationToken cancellationToken)
        => meetingService.InviteesAsync(projectId, cancellationToken);

    [HttpPost("projects/{projectId:long}/meetings")]
    [HasAnyPermission(PermissionCodes.MeetingCreate, PermissionCodes.MeetingManage)]
    public async Task<ActionResult<MeetingResponse>> Create(long projectId, SaveMeetingRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await meetingService.CreateAsync(projectId, request, cancellationToken));

    /// <summary>A meeting about no project, for the people chosen: whoever manages meetings sets them.</summary>
    [HttpPost("meetings")]
    [HasPermission(PermissionCodes.MeetingManage)]
    public async Task<ActionResult<MeetingResponse>> CreateGeneral(SaveGeneralMeetingRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await meetingService.CreateGeneralAsync(request, cancellationToken));

    /// <summary>
    /// Moves, resizes or renames a meeting, and changes a general meeting's people or a project meeting's invitees: any
    /// with meeting:manage, your own with meeting:create.
    /// </summary>
    [HttpPut("meetings/{id:long}")]
    [HasAnyPermission(PermissionCodes.MeetingCreate, PermissionCodes.MeetingManage)]
    public Task<MeetingResponse> Update(long id, SaveMeetingRequest request, CancellationToken cancellationToken)
        => meetingService.UpdateAsync(id, request, cancellationToken);

    /// <summary>
    /// A meeting's notes: what was discussed, decided and comes next. Whoever set it, its people, or someone who manages
    /// meetings writes them; blank removes them.
    /// </summary>
    [HttpPut("meetings/{id:long}/notes")]
    [HasPermission(PermissionCodes.ProjectView)]
    public Task<MeetingResponse> SaveNotes(long id, SaveMeetingNotesRequest request, CancellationToken cancellationToken)
        => meetingService.SaveNotesAsync(id, request, cancellationToken);

    [HttpDelete("meetings/{id:long}")]
    [HasAnyPermission(PermissionCodes.MeetingCreate, PermissionCodes.MeetingManage)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        await meetingService.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
