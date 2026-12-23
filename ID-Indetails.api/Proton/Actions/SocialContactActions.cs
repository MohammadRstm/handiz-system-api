using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/*
 * How someone who reached the company through social media was handled: a lead (an ad form) or an enquiry (the
 * website's contact form) marked contacted, became a client (with the client linked) or not interested, and its note.
 * Internal bookkeeping that reaches no one outside, in the Social family. Each needs the permission of its own list:
 * social_enquiries:view for an enquiry, social_leads:view (super admins by default) for a lead.
 */

public enum ProtonSocialContact
{
    Lead,
    Enquiry,
}

/// <param name="Before">The contact's status, note and client when proposed: if any changed since, the change is refused.</param>
public sealed record SocialContactArgs(ProtonSocialContact Kind, long Id, SocialLeadStatus Status, string? Note, long? ClientId, SocialContactState Before);

public sealed record SocialContactState(SocialLeadStatus Status, string? Note, long? ClientId);

public sealed record SocialContactInput : ProtonActionInput
{
    [Description("lead: someone who filled in an ad form (get_social_leads); enquiry: a message sent through the website's contact form (get_social_enquiries).")]
    public required ProtonSocialContact Kind { get; init; }

    [Description("The lead's or enquiry's id.")]
    public required long Id { get; init; }

    [Description("new, contacted, became_client (with client_id) or not_interested. Leave out to change only the note.")]
    public SocialLeadStatus? Status { get; init; }

    [Description("With became_client: the client it became, from find (type client).")]
    public long? ClientId { get; init; }

    [Description("The note, in the user's own words: it replaces the note it has. An empty text clears it. Leave out to keep it.")]
    public string? Note { get; init; }
}

/// <summary>Marks how a social media lead or website enquiry was handled, through its list's endpoint once confirmed.</summary>
public sealed class ProposeSocialContactStatusTool(ISocialLeadsService leads, ISocialEnquiriesService enquiries, IClientService clients)
    : ProtonActionTool<SocialContactInput, SocialContactArgs>
{
    public override string Name => "propose_social_contact_status";

    public override string Description =>
        "Propose marking how a social media lead (an ad form) or a website enquiry (the contact form) was handled: contacted, " +
        "became a client (linked to the client it became), not interested, or back to new, and its note in the user's own " +
        "words. Only what the user said happened. Nothing is sent to the person. The user checks the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override string? OnlyInDomain => DomainCodes.Social;

    private static readonly IReadOnlyDictionary<ProtonSocialContact, ProtonEndpoint> Kinds = new Dictionary<ProtonSocialContact, ProtonEndpoint>
    {
        [ProtonSocialContact.Lead] = ProtonEndpoint.OfWrite<SocialLeadsController>(nameof(SocialLeadsController.Update)),
        [ProtonSocialContact.Enquiry] = ProtonEndpoint.OfWrite<SocialEnquiriesController>(nameof(SocialEnquiriesController.Update)),
    };

    // the enquiries' endpoint is the tool's own, since the area's admins hold it by default; a lead needs social_leads:view on top
    public override ProtonEndpoint Endpoint => Kinds[ProtonSocialContact.Enquiry];

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints { get; } = Kinds.Values.ToList();

    protected override ProtonEndpoint StepOf(SocialContactArgs args) => Kinds[args.Kind];

    protected override async Task<(SocialContactArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialContactInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // the endpoint of the kind asked for: a list the person may not read is refused before anything is looked up
        await context.RequireAsync(Kinds[input.Kind]);
        var (who, before) = await CurrentAsync(input.Kind, input.Id, cancellationToken);
        var status = input.Status ?? before.Status;
        var clientId = status == SocialLeadStatus.BecameClient ? input.ClientId ?? before.ClientId : null;
        if (status == SocialLeadStatus.BecameClient && clientId is null)
        {
            throw new ProtonToolInputException("Which client did it become? Give its client_id, from find.");
        }

        var note = input.Note is null ? before.Note : string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        var changes = new List<ProtonChange>();
        if (status != before.Status)
        {
            changes.Add(new ProtonChange("Status", Words(before.Status), Words(status)));
        }

        ProtonRef? client = null;
        if (clientId != before.ClientId)
        {
            // named through the clients' own service: one the person can't see is not found
            var linked = clientId is { } id ? await clients.GetAsync(id, cancellationToken) : null;
            var was = before.ClientId is { } old ? (await clients.GetAsync(old, cancellationToken)).Name : null;
            changes.Add(new ProtonChange("Client", was ?? "none", linked?.Name ?? "none"));
            client = linked is null ? null : new ProtonRef(ProtonRefType.Client, linked.Id, linked.Name, linked.Domain);
        }

        if (note != before.Note)
        {
            changes.Add(new ProtonChange("Note", before.Note ?? "none", note ?? "none"));
        }

        if (changes.Count == 0)
        {
            throw new ProtonToolInputException("That changes nothing: it already has that status, client and note.");
        }

        var kind = input.Kind == ProtonSocialContact.Lead ? "lead" : "enquiry";
        return (new SocialContactArgs(input.Kind, input.Id, status, note, clientId, before),
            new ProtonPreview($"Update the {kind} from {who}", changes,
                client is null ? "Nothing is sent to them." : "Nothing is sent to them. The client is marked as found through it, unless it already says how.",
                Area: DomainCodes.Social),
            client);
    }

    // the list the lead or the enquiry is in
    protected override ProtonResultPlace PlaceOf(SocialContactArgs args, ProtonActionDone done)
        => args.Kind == ProtonSocialContact.Lead
            ? ProtonResultPlace.OnPage(ProtonPage.SocialLeads)
            : ProtonResultPlace.OnPage(ProtonPage.SocialEnquiries);

    protected override object RequestOf(SocialContactArgs args) => args.Kind == ProtonSocialContact.Lead
        ? new UpdateSocialLeadRequest { Status = args.Status, Note = args.Note, ClientId = args.ClientId }
        : new UpdateSocialEnquiryRequest { Status = args.Status, Note = args.Note, ClientId = args.ClientId };

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialContactArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var (who, now) = await CurrentAsync(args.Kind, args.Id, cancellationToken);
        if (now != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "It changed since Proton proposed this. Ask again.");
        }

        if (args.Kind == ProtonSocialContact.Lead)
        {
            await leads.UpdateAsync(args.Id, (UpdateSocialLeadRequest)RequestOf(args), cancellationToken);
        }
        else
        {
            await enquiries.UpdateAsync(args.Id, (UpdateSocialEnquiryRequest)RequestOf(args), cancellationToken);
        }

        return new ProtonActionDone($"Updated the {(args.Kind == ProtonSocialContact.Lead ? "lead" : "enquiry")} from {who}.",
            args.Kind == ProtonSocialContact.Lead ? "social_lead" : "social_enquiry", args.Id, []);
    }

    private async Task<(string Who, SocialContactState State)> CurrentAsync(ProtonSocialContact kind, long id, CancellationToken cancellationToken)
    {
        if (kind == ProtonSocialContact.Lead)
        {
            var lead = await leads.GetAsync(id, cancellationToken);
            return (lead.FullName ?? "someone unnamed", new SocialContactState(lead.Status, lead.Note, lead.ClientId));
        }

        var enquiry = await enquiries.GetAsync(id, cancellationToken);
        return (enquiry.Name, new SocialContactState(enquiry.Status, enquiry.Note, enquiry.ClientId));
    }

    private static string Words(SocialLeadStatus status) => SocialWords.Of(status).Replace('_', ' ');
}
