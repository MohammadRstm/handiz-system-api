using ID_Indetails.api.DTO.Request.LeadSearch;
using ID_Indetails.api.DTO.Request.Messaging;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.DTO.Request.Support;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>Talent, Lead Search, messages and the inbox: a job or lead on its own page, a message in its chat, the inbox pages.</summary>
public sealed class InboxResultPlaceCases : IResultPlaceCases
{
    private static ProtonResultPlace Job(long id) => new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.TalentJobs, JobId = id });

    private static JobArgs JobStep(ProtonJobStep step, long? id) => new(step, id, null, null, null);

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_job", JobStep(ProtonJobStep.Create, null), Done("job", 5), Job(5), "a new job"),
        new("propose_job", JobStep(ProtonJobStep.Update, 5), Done("job", 5), Job(5), "a changed job"),
        new("propose_job", JobStep(ProtonJobStep.Open, 5), Done("job", 5), Job(5), "a job put on the careers page"),
        new("propose_job", JobStep(ProtonJobStep.Close, 5), Done("job", 5), Job(5), "a job taken off the careers page"),
        new("propose_delete_job", new DeleteJobArgs(5, DateTime.UnixEpoch), Done("job", 5), ProtonResultPlace.OnPage(ProtonPage.TalentJobs)),
        new("propose_lead_decision", new LeadDecisionArgs(7, new UpdateLeadRequest(), default, null), Done("lead", 7),
            new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.LeadSearchLeads, LeadId = 7 })),
        new("propose_opportunity", new NewOpportunityArgs(new CreateOpportunityRequest()), Done("opportunity", 9), ProtonResultPlace.Of(ProtonRefType.Opportunity, 9)),
        new("propose_opportunity_change", new OpportunityChangeArgs(9, new UpdateOpportunityRequest(), default), Done("opportunity", 9),
            ProtonResultPlace.Of(ProtonRefType.Opportunity, 9)),
        new("propose_opportunity_move", new OpportunityMoveArgs(9, new MoveOpportunityRequest(), default), Done("opportunity", 9),
            ProtonResultPlace.Of(ProtonRefType.Opportunity, 9)),
        new("propose_opportunity_note", new OpportunityNoteArgs(9, new AddOpportunityNoteRequest(), default), Done("opportunity", 9),
            ProtonResultPlace.Of(ProtonRefType.Opportunity, 9)),
        new("propose_send_message", new SendMessageArgs(3, null, new SendMessageRequest { Body = "Hi" }), Done("message", 1),
            ProtonResultPlace.OnSurface(ProtonSurface.MessagePerson, 3), "a direct message"),
        new("propose_send_message", new SendMessageArgs(null, 4, new SendMessageRequest { Body = "Hi" }), Done("message", 1),
            ProtonResultPlace.OnSurface(ProtonSurface.MessageTeam, 4), "a department chat"),
        new("propose_send_message", new SendMessageArgs(null, null, new SendMessageRequest { Body = "Hi" }, 6), Done("message", 1),
            ProtonResultPlace.OnSurface(ProtonSurface.MessageGroup, itemId: 6), "a chat group"),
        new("propose_mark_chat_read", new MarkChatReadArgs(3, null), Done("chat", 3), ProtonResultPlace.OnPage(ProtonPage.Messages)),
        new("propose_mark_notifications_read", new MarkNotificationsReadArgs([1, 2], false), Done("notification", 1),
            ProtonResultPlace.OnPage(ProtonPage.Notifications)),
        new("propose_send_announcement", new AnnouncementArgs(new SendMessageRequest { Body = "Hello all" }), Done("message", 1),
            ProtonResultPlace.OnSurface(ProtonSurface.Announcements)),
        new("propose_report_bug", new ReportBugArgs(new ReportBugRequest { Description = "It broke" }), Done("bug_report", 0),
            new ProtonResultPlace.Nowhere("A bug report goes to the developer and is listed on no page the app can open.")),
    ];
}
