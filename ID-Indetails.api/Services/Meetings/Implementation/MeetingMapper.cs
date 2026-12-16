using ID_Indetails.api.Business.Meetings;
using ID_Indetails.api.DTO.Response.Meetings;
using ID_Indetails.api.Repositories.Meetings.Abstraction;

namespace ID_Indetails.api.Services.Meetings.Implementation;

internal static class MeetingMapper
{
    public static MeetingResponse ToResponse(MeetingView m, MeetingRules.Viewer viewer) => new(
        m.Id,
        m.ProjectId is { } projectId ? new MeetingProjectResponse(projectId, m.ProjectTitle ?? string.Empty, m.ProjectIcon, m.ProjectTint) : null,
        m.Domain,
        m.StartsAt,
        m.EndsAt,
        (int)(m.EndsAt - m.StartsAt).TotalMinutes,
        m.Topic,
        m.Description,
        m.CreatedById is { } id && m.CreatedByName is { } name ? new MeetingPersonResponse(id, name) : null,
        m.Attendees.Select(a => new MeetingPersonResponse(a.Id, a.Name)).ToList(),
        m.CreatedAt,
        m.UpdatedAt,
        m.Notes,
        m.Notes is null ? null : m.NotesUpdatedAt,
        m.Notes is not null && m.NotesUpdatedBy is { } writer ? new MeetingPersonResponse(writer.Id, writer.Name) : null,
        MeetingRules.CanWriteNotes(viewer.ManagesMeetings, m.CreatedById, m.Attendees.Select(a => a.Id).ToList(), viewer.UserId));
}
