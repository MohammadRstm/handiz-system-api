using System.ComponentModel;
using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.DTO.Response.Opportunities;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.LeadSearch.Abstraction;
using ID_Indetails.api.Services.Opportunities.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/*
 * The opportunity board's everyday changes: a new opportunity, its details, owner and next step, a move and a note. A
 * contact's details, winning one (which needs its client) and deleting one stay on its page (ProtonCoverage). Nothing
 * here contacts anyone or spends anything.
 */

public sealed record NewOpportunityArgs(CreateOpportunityRequest Request);

/// <param name="Changed">When the opportunity last changed, as proposed: a change since then refuses this one.</param>
public sealed record OpportunityChangeArgs(long OpportunityId, UpdateOpportunityRequest Request, DateTime Changed);

/// <param name="Changed">When the opportunity last changed, as proposed: a change since then refuses this one.</param>
public sealed record OpportunityMoveArgs(long OpportunityId, MoveOpportunityRequest Request, DateTime Changed);

/// <param name="Changed">When the opportunity last changed, as proposed: a change since then refuses this one.</param>
public sealed record OpportunityNoteArgs(long OpportunityId, AddOpportunityNoteRequest Request, DateTime Changed);

public sealed record NewOpportunityInput : ProtonActionInput
{
    [Description("The work in a few words, as the user said it or from the lead: \"Seafront hotel, Jeddah\".")]
    public required string Name { get; init; }

    [Description("The company or person the work is for. For a lead with an organisation, leave it out to take the lead's.")]
    public string? Company { get; init; }

    [Description("The lead it is made from, from get_leads. Its market, city and service are taken from it, and it is shortlisted.")]
    public long? LeadId { get; init; }

    [Description("How it was found, when it is not from a lead: referral, past_client, partner, event or other. Ask when the user didn't say.")]
    public OpportunitySource? Source { get; init; }

    [Description("Who introduced the company, when the user said.")]
    public string? IntroducedBy { get; init; }

    public LeadService? Service { get; init; }

    [Description("A two-letter country code, such as SA or LB.")]
    public string? Market { get; init; }

    public string? City { get; init; }

    [Description("Who owns it, from find. Leave out for the user themselves.")]
    public long? OwnerId { get; init; }

    [Description("Where it stands already: research (nobody contacted yet, the usual), contacted, meeting or proposal.")]
    public OpportunityStage? Stage { get; init; }

    [Description("What happens next, in the user's words. Never invent one.")]
    public string? NextStep { get; init; }

    [Description("The day the next step is due.")]
    public DateOnly? NextStepBy { get; init; }
}

/// <summary>Adds an opportunity by hand or from a lead, through POST /api/opportunities once confirmed.</summary>
public sealed class ProposeOpportunityTool(IOpportunityService opportunities, ILeadService leads) : ProtonActionTool<NewOpportunityInput, NewOpportunityArgs>
{
    public override string Name => "propose_opportunity";

    public override string Description =>
        "Propose adding an opportunity to the board: work the company is trying to win, from one of Lead Search's leads (lead_id) or in " +
        "the user's own words. One made from a website enquiry or an ad lead is added on that enquiry's or lead's own page, which keeps " +
        "the contact they sent. Never put a person's email or phone in it.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override string? OnlyInDomain => DomainCodes.Leads;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<OpportunitiesController>(nameof(OpportunitiesController.Create));

    protected override string? OpensLabel(NewOpportunityArgs args, ProtonRef? target) => "the new opportunity";

    protected override ProtonResultPlace PlaceOf(NewOpportunityArgs args, ProtonActionDone done) => OpportunityCard.PlaceOf(done);

    protected override async Task<(NewOpportunityArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        NewOpportunityInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var details = new OpportunityDetailsRequest
        {
            Name = input.Name.Trim(),
            Organisation = input.Company?.Trim() ?? string.Empty,
            Service = input.Service,
            Market = input.Market,
            City = input.City,
            Source = input.Source,
            IntroducedBy = input.IntroducedBy,
        };
        if (input.LeadId is { } leadId)
        {
            var lead = await leads.GetAsync(leadId, cancellationToken);
            var there = (await opportunities.ListAsync(new OpportunitiesQuery { LeadId = leadId }, cancellationToken)).Items;
            if (there is [var made, ..])
            {
                throw new ProtonToolInputException($"This lead already has an opportunity: {made.Name} (id {made.Id}, {SocialWords.Of(made.Stage)}).");
            }

            details = details with
            {
                Organisation = details.Organisation.Length > 0 ? details.Organisation : lead.PrivatePerson ? string.Empty : lead.Organisation ?? string.Empty,
                Service = details.Service ?? lead.Service,
                Market = details.Market ?? lead.Market,
                City = details.City ?? lead.City,
                Source = null,
            };
        }
        else
        {
            OpportunityRules.CheckTypedSource(details.Source).ThrowIfDenied();
        }

        if (details.Organisation.Length == 0)
        {
            throw new ProtonToolInputException("Who is the work for? Ask the user: the lead has no organisation.");
        }

        var request = new CreateOpportunityRequest
        {
            Details = details,
            LeadId = input.LeadId,
            OwnerId = input.OwnerId,
            Stage = input.Stage ?? OpportunityStage.Research,
            NextStep = input.NextStep is null && input.NextStepBy is null ? null : new OpportunityNextStepRequest { Text = input.NextStep, On = input.NextStepBy },
        };
        var changes = new List<ProtonChange>
        {
            new("Company", null, details.Organisation),
            new("Stage", null, SocialWords.Of(request.Stage)),
            new("Owner", null, request.OwnerId is { } owner ? await OpportunityCard.OwnerAsync(opportunities, owner, cancellationToken) : "you"),
            new("Found through", null, input.LeadId is null ? OpportunityCard.Words(details.Source!.Value) : "Lead Search"),
        };
        AddIf(changes, "Introduced by", details.IntroducedBy);
        AddIf(changes, "Service", details.Service is { } service ? OpportunityCard.Words(service) : null);
        AddIf(changes, "Where", string.Join(", ", new[] { details.City, details.Market }.Where(p => !string.IsNullOrWhiteSpace(p))));
        AddIf(changes, "Next step", OpportunityRules.NextStepText(request.NextStep?.Text, request.NextStep?.On));
        return (new NewOpportunityArgs(request),
            new ProtonPreview($"Add the opportunity {details.Name}", changes, input.LeadId is null ? null : "The lead is shortlisted too.", Area: DomainCodes.Leads),
            null);
    }

    protected override object RequestOf(NewOpportunityArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(NewOpportunityArgs args, ProtonToolContext context, CancellationToken cancellationToken)
        => OpportunityCard.Done("Added the opportunity", await opportunities.CreateAsync(args.Request, cancellationToken));

    private static void AddIf(List<ProtonChange> changes, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            changes.Add(new ProtonChange(label, null, value));
        }
    }
}

public sealed record OpportunityChangeInput : ProtonActionInput
{
    [Description("The opportunity's id, from get_opportunities.")]
    public required long OpportunityId { get; init; }

    [Description("What it is called, if that changes. Leave out anything here that stays as it is.")]
    public string? Name { get; init; }

    public string? Company { get; init; }

    public LeadService? Service { get; init; }

    [Description("A two-letter country code.")]
    public string? Market { get; init; }

    public string? City { get; init; }

    [Description("Who introduced it.")]
    public string? IntroducedBy { get; init; }

    [Description("Its new owner's id, from find.")]
    public long? OwnerId { get; init; }

    [Description("What happens next, in the user's words; it replaces the step there. An empty text clears it.")]
    public string? NextStep { get; init; }

    [Description("The day the next step is due. On its own it moves the day of the step there.")]
    public DateOnly? NextStepBy { get; init; }
}

/// <summary>Changes an opportunity's details, owner or next step, through PATCH /api/opportunities/{id} once confirmed.</summary>
public sealed class ProposeOpportunityChangeTool(IOpportunityService opportunities) : ProtonActionTool<OpportunityChangeInput, OpportunityChangeArgs>
{
    public override string Name => "propose_opportunity_change";

    public override string Description =>
        "Propose changing an opportunity's owner, next step or details (name, company, service, place, who introduced it): only what the " +
        "user asked. Read it with get_opportunities first. Its stage is propose_opportunity_move; its contact's email and phone are typed " +
        "on its page.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override string? OnlyInDomain => DomainCodes.Leads;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<OpportunitiesController>(nameof(OpportunitiesController.Update));

    protected override ProtonResultPlace PlaceOf(OpportunityChangeArgs args, ProtonActionDone done) => OpportunityCard.PlaceOf(done);

    protected override async Task<(OpportunityChangeArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        OpportunityChangeInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await opportunities.GetAsync(input.OpportunityId, cancellationToken);
        var now = current.Summary;
        var details = new OpportunityDetailsRequest
        {
            Name = input.Name?.Trim() ?? now.Name,
            Organisation = input.Company?.Trim() ?? now.Organisation,
            Service = input.Service ?? now.Service,
            Market = input.Market?.Trim().ToUpperInvariant() ?? now.Market,
            City = input.City?.Trim() ?? now.City,
            IntroducedBy = input.IntroducedBy?.Trim() ?? current.IntroducedBy,
        };
        var changes = new List<ProtonChange>();
        AddIfChanged(changes, "Name", now.Name, details.Name);
        AddIfChanged(changes, "Company", now.Organisation, details.Organisation);
        AddIfChanged(changes, "Service", now.Service is { } was ? OpportunityCard.Words(was) : null, details.Service is { } service ? OpportunityCard.Words(service) : null);
        AddIfChanged(changes, "Country", now.Market, details.Market);
        AddIfChanged(changes, "City", now.City, details.City);
        AddIfChanged(changes, "Introduced by", current.IntroducedBy, details.IntroducedBy);
        var detailsChanged = changes.Count > 0;

        var ownerId = input.OwnerId is { } owner && owner != now.Owner.Id ? owner : (long?)null;
        if (ownerId is { } next)
        {
            changes.Add(new ProtonChange("Owner", now.Owner.Name, await OpportunityCard.OwnerAsync(opportunities, next, cancellationToken)));
        }

        OpportunityNextStepRequest? step = null;
        if (input.NextStep is not null || input.NextStepBy is not null)
        {
            OpportunityRules.CheckNextStep(now.Stage).ThrowIfDenied();
            var text = input.NextStep is null ? now.NextStep : string.IsNullOrWhiteSpace(input.NextStep) ? null : input.NextStep.Trim();
            if (text is null && input.NextStepBy is not null)
            {
                throw new ProtonToolInputException("Say what the next step is, not only its day.");
            }

            // a new step doesn't keep the day of the one it replaces
            if ((text, input.NextStepBy) != (now.NextStep, now.NextStepOn))
            {
                step = new OpportunityNextStepRequest { Text = text, On = input.NextStepBy };
                AddIfChanged(changes, "Next step", OpportunityRules.NextStepText(now.NextStep, now.NextStepOn), OpportunityRules.NextStepText(text, step.On));
            }
        }

        if (!detailsChanged && ownerId is null && step is null)
        {
            throw new ProtonToolInputException("That changes nothing: the opportunity already says so.");
        }

        return (new OpportunityChangeArgs(now.Id, new UpdateOpportunityRequest { Details = detailsChanged ? details : null, OwnerId = ownerId, NextStep = step }, current.UpdatedAt),
            new ProtonPreview($"Change the opportunity {now.Name}", changes, Area: DomainCodes.Leads),
            OpportunityCard.Ref(now));
    }

    protected override object RequestOf(OpportunityChangeArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(OpportunityChangeArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await OpportunityCard.CheckUnchangedAsync(opportunities, args.OpportunityId, args.Changed, cancellationToken);
        return OpportunityCard.Done("Changed the opportunity", await opportunities.UpdateAsync(args.OpportunityId, args.Request, cancellationToken));
    }

    private static void AddIfChanged(List<ProtonChange> changes, string label, string? before, string? after)
    {
        var (was, now) = (string.IsNullOrWhiteSpace(before) ? null : before, string.IsNullOrWhiteSpace(after) ? null : after);
        if (was != now)
        {
            changes.Add(new ProtonChange(label, was ?? "none", now ?? "none"));
        }
    }
}

public sealed record OpportunityMoveInput : ProtonActionInput
{
    [Description("The opportunity's id, from get_opportunities.")]
    public required long OpportunityId { get; init; }

    [Description("research, contacted, meeting, proposal or lost. An open stage opens a closed one again. Never won: that is done on its page.")]
    public required OpportunityStage Stage { get; init; }

    [Description("Why, for lost only, as the user said: architect_appointed, price, no_reply, not_a_fit, cancelled or other. Ask when they didn't say.")]
    public OpportunityLostReason? LostReason { get; init; }

    [Description("What was said or agreed, in the user's words, if they told you.")]
    public string? Note { get; init; }

    [Description("What happens next, in the user's words, if they told you. Not with lost.")]
    public string? NextStep { get; init; }

    [Description("The day that next step is due.")]
    public DateOnly? NextStepBy { get; init; }
}

/// <summary>Moves an opportunity between the open stages, loses it or opens it again, through POST /api/opportunities/{id}/move once confirmed.</summary>
public sealed class ProposeOpportunityMoveTool(IOpportunityService opportunities) : ProtonActionTool<OpportunityMoveInput, OpportunityMoveArgs>
{
    public override string Name => "propose_opportunity_move";

    public override string Description =>
        "Propose moving an opportunity to another stage, losing it with a reason or opening a closed one again, with a note and the next " +
        "step when the user gave them. Read it with get_opportunities first. Winning one needs its client, so open its page for that.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override string? OnlyInDomain => DomainCodes.Leads;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<OpportunitiesController>(nameof(OpportunitiesController.Move));

    protected override ProtonResultPlace PlaceOf(OpportunityMoveArgs args, ProtonActionDone done) => OpportunityCard.PlaceOf(done);

    protected override async Task<(OpportunityMoveArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        OpportunityMoveInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await opportunities.GetAsync(input.OpportunityId, cancellationToken);
        var now = current.Summary;
        OpportunityRules.CheckMove(now.Stage, input.Stage, input.LostReason).ThrowIfDenied();
        var request = new MoveOpportunityRequest
        {
            Stage = input.Stage,
            LostReason = input.LostReason,
            Note = input.Note,
            NextStep = input.NextStep is null && input.NextStepBy is null
                ? null
                : new OpportunityNextStepRequest { Text = input.NextStep ?? now.NextStep, On = input.NextStepBy },
        };
        var changes = new List<ProtonChange> { new("Stage", SocialWords.Of(now.Stage), SocialWords.Of(input.Stage)) };
        if (input.LostReason is { } reason)
        {
            changes.Add(new ProtonChange("Why", null, OpportunityRules.Words(reason)));
        }

        if (!string.IsNullOrWhiteSpace(input.Note))
        {
            changes.Add(new ProtonChange("Note", null, input.Note.Trim()));
        }

        if (request.NextStep is { } step)
        {
            changes.Add(new ProtonChange("Next step", OpportunityRules.NextStepText(now.NextStep, now.NextStepOn) ?? "none",
                OpportunityRules.NextStepText(step.Text, step.On) ?? "none"));
        }

        var note = input.Stage == OpportunityStage.Lost && now.NextStep is not null ? "Its next step is cleared."
            : now.Stage == OpportunityStage.Won ? "It is no longer tied to the client it became. The client stays." : null;
        return (new OpportunityMoveArgs(now.Id, request, current.UpdatedAt),
            new ProtonPreview($"Move {now.Name} to {SocialWords.Of(input.Stage)}", changes, note, Area: DomainCodes.Leads),
            OpportunityCard.Ref(now));
    }

    protected override object RequestOf(OpportunityMoveArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(OpportunityMoveArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await OpportunityCard.CheckUnchangedAsync(opportunities, args.OpportunityId, args.Changed, cancellationToken);
        return OpportunityCard.Done($"Moved to {SocialWords.Of(args.Request.Stage)}", await opportunities.MoveAsync(args.OpportunityId, args.Request, cancellationToken));
    }
}

public sealed record OpportunityNoteInput : ProtonActionInput
{
    [Description("The opportunity's id, from get_opportunities.")]
    public required long OpportunityId { get; init; }

    [Description("The note, in the user's own words. Never a person's email or phone.")]
    public required string Text { get; init; }

    [Description("true when the note says someone of the company was in touch with them: a call, a visit, a message sent.")]
    public bool ContactMade { get; init; }
}

/// <summary>Adds a line to an opportunity's history, through POST /api/opportunities/{id}/notes once confirmed.</summary>
public sealed class ProposeOpportunityNoteTool(IOpportunityService opportunities) : ProtonActionTool<OpportunityNoteInput, OpportunityNoteArgs>
{
    public override string Name => "propose_opportunity_note";

    public override string Description =>
        "Propose adding a note to an opportunity's history, in the user's own words: what was said, or that someone was in touch with them " +
        "(contact_made). A note can't be edited or taken out later. Its next step is propose_opportunity_change.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override string? OnlyInDomain => DomainCodes.Leads;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<OpportunitiesController>(nameof(OpportunitiesController.AddNote));

    protected override ProtonResultPlace PlaceOf(OpportunityNoteArgs args, ProtonActionDone done) => OpportunityCard.PlaceOf(done);

    protected override async Task<(OpportunityNoteArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        OpportunityNoteInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await opportunities.GetAsync(input.OpportunityId, cancellationToken);
        var now = current.Summary;
        if (input.ContactMade && !current.CanKeepContact)
        {
            OpportunityRules.ContactTooEarly.ThrowIfDenied();
        }

        return (new OpportunityNoteArgs(now.Id, new AddOpportunityNoteRequest { Text = input.Text.Trim(), ContactMade = input.ContactMade }, current.UpdatedAt),
            new ProtonPreview($"Add a note to {now.Name}", [new ProtonChange(input.ContactMade ? "Contact made" : "Note", null, input.Text.Trim())], Area: DomainCodes.Leads),
            OpportunityCard.Ref(now));
    }

    protected override object RequestOf(OpportunityNoteArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(OpportunityNoteArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await OpportunityCard.CheckUnchangedAsync(opportunities, args.OpportunityId, args.Changed, cancellationToken);
        return OpportunityCard.Done("Added the note to", await opportunities.AddNoteAsync(args.OpportunityId, args.Request, cancellationToken));
    }
}

/// <summary>What the opportunity cards share.</summary>
internal static class OpportunityCard
{
    public static ProtonRef Ref(OpportunityRowResponse o) => new(ProtonRefType.Opportunity, o.Id, o.Name, DomainCodes.Leads);

    public static ProtonResultPlace PlaceOf(ProtonActionDone done) => ProtonResultPlace.Of(ProtonRefType.Opportunity, done.ResultId);

    public static ProtonActionDone Done(string what, OpportunityResponse o)
        => new($"{what}: {ProtonText.Cut(o.Summary.Name, 80)}.", "opportunity", o.Summary.Id, [Ref(o.Summary)]);

    /// <summary>Its owner's name, for someone who can see the board; anyone else can't own one.</summary>
    public static async Task<string> OwnerAsync(IOpportunityService opportunities, long ownerId, CancellationToken cancellationToken)
        => (await opportunities.OwnersAsync(cancellationToken)).Items.FirstOrDefault(p => p.Id == ownerId)?.Name
            ?? throw new ProtonToolInputException("That person can't see the opportunity board, so they can't own one.");

    public static async Task CheckUnchangedAsync(IOpportunityService opportunities, long id, DateTime changed, CancellationToken cancellationToken)
    {
        if ((await opportunities.GetAsync(id, cancellationToken)).UpdatedAt != changed)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The opportunity changed since Proton proposed this. Ask again.");
        }
    }

    public static string Words<T>(T value) where T : struct, Enum => SocialWords.Of(value).Replace('_', ' ');
}
