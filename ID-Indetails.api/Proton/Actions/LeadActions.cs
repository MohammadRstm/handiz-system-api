using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.LeadSearch;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.LeadSearch.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/*
 * Lead Search's decisions on a lead: shortlisting, dismissing or putting it back, and its note. They spend nothing, but
 * they need lead_search:run, which does, so they are strong and in the Money family (off by default). Searches, deeper
 * looks, the profile and the objectives stay on the Leads pages (ProtonCoverage).
 */

/// <param name="StatusBefore">The lead's status when proposed; with <paramref name="NoteBefore"/>, if either changed since, the change is refused.</param>
public sealed record LeadDecisionArgs(long LeadId, UpdateLeadRequest Request, LeadStatus StatusBefore, string? NoteBefore);

public sealed record LeadDecisionInput : ProtonActionInput
{
    [Description("The lead's id, from get_leads.")]
    public required long LeadId { get; init; }

    [Description("shortlisted to keep it in view, dismissed to set it aside (it leaves the list unless asked for), or new to put it back. Leave out to change only the note.")]
    public LeadStatus? Status { get; init; }

    [Description("The lead's note, in the user's own words: it replaces the note it has. An empty text clears it. Leave out to keep it.")]
    public string? Note { get; init; }
}

/// <summary>Shortlists, dismisses or puts back one of Lead Search's leads, or changes its note, through the lead's endpoint once confirmed.</summary>
public sealed class ProposeLeadDecisionTool(ILeadService leads) : ProtonActionTool<LeadDecisionInput, LeadDecisionArgs>
{
    public override string Name => "propose_lead_decision";

    public override string Description =>
        "Propose shortlisting, dismissing or putting back (new) one of the leads Lead Search found, or changing its note in the " +
        "user's own words: only what the user asked. Read the lead with get_leads first. It starts no search and spends nothing; " +
        "a deeper look stays on the lead's page. The user checks the lead's organisation on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override string? OnlyInDomain => DomainCodes.Leads;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<LeadsController>(nameof(LeadsController.Update));

    protected override async Task<(LeadDecisionArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        LeadDecisionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var lead = await leads.GetAsync(input.LeadId, cancellationToken);
        var who = lead.PrivatePerson ? "a private person's request" : lead.Organisation ?? "an unnamed organisation";
        var status = input.Status is { } asked && asked != lead.Status ? asked : (LeadStatus?)null;
        var note = input.Note is { } given && (string.IsNullOrWhiteSpace(given) ? null : given.Trim()) != lead.Note ? given : null;
        if (status is null && note is null)
        {
            throw new ProtonToolInputException("That changes nothing: the lead already has that status and note.");
        }

        var changes = new List<ProtonChange>();
        if (status is { } now)
        {
            changes.Add(new ProtonChange("Status", SocialWords.Of(lead.Status), SocialWords.Of(now)));
        }

        if (note is not null)
        {
            changes.Add(new ProtonChange("Note", lead.Note ?? "none", string.IsNullOrWhiteSpace(note) ? "none" : note.Trim()));
        }

        var title = status switch
        {
            LeadStatus.Shortlisted => $"Shortlist the lead from {who}",
            LeadStatus.Dismissed => $"Dismiss the lead from {who}",
            LeadStatus.New => $"Put the lead from {who} back to new",
            _ => $"Change the note on the lead from {who}",
        };
        return (new LeadDecisionArgs(lead.Id, new UpdateLeadRequest { Status = status, Note = note }, lead.Status, lead.Note),
            new ProtonPreview(title, changes,
                status == LeadStatus.Dismissed ? "It leaves the Leads list, which shows dismissed leads only when asked for." : null,
                Confirm: ProtonConfirm.Typed, Phrase: who, Area: DomainCodes.Leads),
            null);
    }

    protected override object RequestOf(LeadDecisionArgs args) => args.Request;

    // the lead's own page, where its decision and note show
    protected override ProtonResultPlace PlaceOf(LeadDecisionArgs args, ProtonActionDone done)
        => new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.LeadSearchLeads, LeadId = args.LeadId });

    protected override async Task<ProtonActionDone> ExecuteAsync(LeadDecisionArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var lead = await leads.GetAsync(args.LeadId, cancellationToken);
        if (lead.Status != args.StatusBefore || lead.Note != args.NoteBefore)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The lead changed since Proton proposed this. Ask again.");
        }

        var updated = await leads.UpdateAsync(lead.Id, args.Request, cancellationToken);
        return new ProtonActionDone(
            args.Request.Status is null ? "Changed the lead's note." : $"The lead is {SocialWords.Of(updated.Status)}.", "lead", updated.Id, []);
    }
}
