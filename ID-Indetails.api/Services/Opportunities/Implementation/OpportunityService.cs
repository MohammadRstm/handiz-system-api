using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Opportunities;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Clients.Abstraction;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.LeadSearch.Abstraction;
using ID_Indetails.api.Repositories.Opportunities.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Opportunities.Abstraction;

namespace ID_Indetails.api.Services.Opportunities.Implementation;

public sealed class OpportunityService(
    IOpportunityRepository opportunities,
    ILeadSearchRepository leads,
    IClientRepository clients,
    OpportunityOrigins origins,
    INotificationSender people,
    IPermissionService permissions,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IClock clock) : IOpportunityService
{
    private const string NotFound = "Opportunity not found.";

    public async Task<OpportunitiesResponse> ListAsync(OpportunitiesQuery query, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.OpportunityView, cancellationToken);
        var today = clock.CompanyToday;
        var (items, total) = await opportunities.ListAsync(new OpportunityFilter(
            query.Show, query.Stage, query.Source, query.OwnerId, query.Late, query.WithoutNextStep,
            (query.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            query.LeadId, query.WebsiteEnquiryId, query.SocialLeadId, today, query.Page, query.PageSize), cancellationToken);
        var names = await leads.NamesAsync(items.Select(o => o.OwnerId).Distinct().ToList(), cancellationToken);
        return new OpportunitiesResponse(items.Select(o => Row(o, names, today)).ToList(), total, query.Page, query.PageSize);
    }

    public async Task<OpportunitySummaryResponse> SummaryAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.OpportunityView, cancellationToken);
        var today = clock.CompanyToday;
        var month = new DateOnly(today.Year, today.Month, 1);
        var open = await opportunities.OpenCountsAsync(today, cancellationToken);
        var reached = OpportunityRules.Reached(await opportunities.MovesSinceAsync(clock.CompanyDayStartUtc(month), cancellationToken));
        return new OpportunitySummaryResponse(
            Counts(open.ToDictionary(c => c.Stage, c => c.Count)), open.Sum(c => c.Late), open.Sum(c => c.WithoutNextStep), month, Counts(reached));
    }

    public async Task<OpportunityOwnersResponse> OwnersAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.OpportunityView, cancellationToken);
        var names = await leads.NamesAsync(
            await people.HoldersAsync(DomainCodes.Leads, PermissionCodes.OpportunityView, cancellationToken), cancellationToken);
        return new OpportunityOwnersResponse(names.OrderBy(n => n.Value, StringComparer.OrdinalIgnoreCase).Select(n => new PersonRefResponse(n.Key, n.Value)).ToList());
    }

    public async Task<OpportunityResponse> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        var actor = await RequireAsync(PermissionCodes.OpportunityView, cancellationToken);
        return await DescribeAsync(actor, await FindAsync(id, forUpdate: false, cancellationToken), cancellationToken);
    }

    public async Task<OpportunityResponse> CreateAsync(CreateOpportunityRequest request, CancellationToken cancellationToken = default)
    {
        var actor = await RequireAsync(PermissionCodes.OpportunityManage, cancellationToken);
        var now = clock.UtcNow;
        var opportunity = new Opportunity
        {
            Stage = request.Stage,
            StageSince = now,
            OwnerId = request.OwnerId ?? actor.UserId,
            CreatedById = actor.UserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await CheckOwnerAsync(opportunity.OwnerId, cancellationToken);
        if (await origins.StartFromAsync(opportunity, request, actor, cancellationToken) is null)
        {
            OpportunityRules.CheckTypedSource(request.Details.Source).ThrowIfDenied();
            opportunity.Source = request.Details.Source!.Value;
        }
        else if (request.Details.Source is { } typed && typed != opportunity.Source)
        {
            throw new RequestValidationException(ErrorCodes.ValidationFailed, "details.source", "The record it is made from says how it was found.");
        }

        SetDetails(opportunity, request.Details);
        SetNextStep(opportunity, request.NextStep);
        opportunity.Events.Add(Entry(actor, now, OpportunityEventKind.Created, to: opportunity.Stage,
            text: OpportunityRules.NextStepText(opportunity.NextStep, opportunity.NextStepOn)));
        opportunities.Add(opportunity);
        // someone else may have made one from the same record a moment ago: the unique index decides
        if (!await unitOfWork.TrySaveChangesAsync(cancellationToken))
        {
            throw OpportunityOrigins.Exists(request);
        }

        return await DescribeAsync(actor, opportunity, cancellationToken);
    }

    public async Task<OpportunityResponse> UpdateAsync(long id, UpdateOpportunityRequest request, CancellationToken cancellationToken = default)
    {
        var actor = await RequireAsync(PermissionCodes.OpportunityManage, cancellationToken);
        var opportunity = await FindAsync(id, forUpdate: true, cancellationToken);
        var now = clock.UtcNow;
        if (request.Details is { } details)
        {
            // how one made from a record was found is that record's to say
            if (details.Source is { } source && source != opportunity.Source)
            {
                if (OpportunityRules.IsFromRecord(opportunity.Source))
                {
                    throw new RequestValidationException(ErrorCodes.ValidationFailed, "details.source", "The record it was made from says how it was found.");
                }

                OpportunityRules.CheckTypedSource(source).ThrowIfDenied();
                opportunity.Source = source;
            }

            SetDetails(opportunity, details);
        }

        if (request.OwnerId is { } ownerId && ownerId != opportunity.OwnerId)
        {
            await CheckOwnerAsync(ownerId, cancellationToken);
            opportunity.OwnerId = ownerId;
            var names = await leads.NamesAsync([ownerId], cancellationToken);
            Record(opportunity, Entry(actor, now, OpportunityEventKind.Owner, text: names.GetValueOrDefault(ownerId)));
        }

        if (request.NextStep is not null)
        {
            OpportunityRules.CheckNextStep(opportunity.Stage).ThrowIfDenied();
            RecordNextStep(opportunity, request.NextStep, actor, now);
        }

        opportunity.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DescribeAsync(actor, opportunity, cancellationToken);
    }

    public async Task<OpportunityResponse> MoveAsync(long id, MoveOpportunityRequest request, CancellationToken cancellationToken = default)
    {
        var actor = await RequireAsync(PermissionCodes.OpportunityManage, cancellationToken);
        var opportunity = await FindAsync(id, forUpdate: true, cancellationToken);
        OpportunityRules.CheckMove(opportunity.Stage, request.Stage, request.LostReason).ThrowIfDenied();
        var now = clock.UtcNow;
        MoveTo(opportunity, request.Stage, actor, now, OpportunityRules.MoveText(request.LostReason, Clean(request.Note)));
        opportunity.LostReason = request.LostReason;
        if (request.NextStep is not null)
        {
            RecordNextStep(opportunity, request.NextStep, actor, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DescribeAsync(actor, opportunity, cancellationToken);
    }

    public async Task<OpportunityResponse> AddNoteAsync(long id, AddOpportunityNoteRequest request, CancellationToken cancellationToken = default)
    {
        var actor = await RequireAsync(PermissionCodes.OpportunityManage, cancellationToken);
        var opportunity = await FindAsync(id, forUpdate: false, cancellationToken);
        if (request.ContactMade)
        {
            await CheckContactAsync(opportunity, cancellationToken);
        }

        // a note changes nothing about the opportunity itself, so a change proposed before it still stands
        Record(opportunity, Entry(actor, clock.UtcNow, request.ContactMade ? OpportunityEventKind.ContactMade : OpportunityEventKind.Note, text: request.Text.Trim()));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DescribeAsync(actor, opportunity, cancellationToken);
    }

    public async Task<OpportunityResponse> SetContactAsync(long id, OpportunityContactRequest request, CancellationToken cancellationToken = default)
    {
        var actor = await RequireAsync(PermissionCodes.OpportunityManage, cancellationToken);
        var opportunity = await FindAsync(id, forUpdate: true, cancellationToken);
        var (name, role, email, phone) = (Clean(request.Name), Clean(request.Role), Clean(request.Email), Clean(request.Phone));
        // taking someone's details off is always allowed
        if ((name ?? role ?? email ?? phone) is not null)
        {
            await CheckContactAsync(opportunity, cancellationToken);
        }

        (opportunity.ContactName, opportunity.ContactRole, opportunity.ContactEmail, opportunity.ContactPhone) = (name, role, email, phone);
        opportunity.UpdatedAt = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DescribeAsync(actor, opportunity, cancellationToken);
    }

    public async Task<OpportunityResponse> WinAsync(long id, WinOpportunityRequest request, CancellationToken cancellationToken = default)
    {
        var actor = await RequireAsync(PermissionCodes.OpportunityManage, cancellationToken);
        var opportunity = await FindAsync(id, forUpdate: true, cancellationToken);
        OpportunityRules.CheckWin(opportunity.Stage).ThrowIfDenied();
        var client = await clients.GetForUpdateAsync(request.ClientId, cancellationToken);
        if (client is null || !MaySee(actor, client.DomainCode))
        {
            throw new RequestValidationException(ErrorCodes.ValidationFailed, "clientId", "That client doesn't exist.");
        }

        var now = clock.UtcNow;
        MoveTo(opportunity, OpportunityStage.Won, actor, now, text: null);
        opportunity.ClientId = client.Id;
        // unless someone already said how the client found the company
        var enquirySource = await origins.BecameClientAsync(opportunity, client.Id, actor, now, cancellationToken);
        client.Source ??= OpportunityRules.ClientSourceOf(opportunity.Source, enquirySource);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DescribeAsync(actor, opportunity, cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.OpportunityManage, cancellationToken);
        opportunities.Remove(await FindAsync(id, forUpdate: true, cancellationToken));
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<UserAccess> RequireAsync(string permission, CancellationToken cancellationToken)
        => (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(permission);

    private async Task<Opportunity> FindAsync(long id, bool forUpdate, CancellationToken cancellationToken)
        => await opportunities.GetAsync(id, forUpdate, cancellationToken) ?? throw new NotFoundException(NotFound);

    /// <summary>An owner has to be able to open the board: an active person holding <c>opportunity:view</c>.</summary>
    private async Task CheckOwnerAsync(long ownerId, CancellationToken cancellationToken)
    {
        var owner = await permissions.GetAccessAsync(ownerId, cancellationToken);
        if (!owner.Has(PermissionCodes.OpportunityView) || !owner.CanSee(DomainCodes.Leads))
        {
            throw new RequestValidationException(ErrorCodes.ValidationFailed, "ownerId", "Choose someone who can see the opportunity board.");
        }
    }

    private static void SetDetails(Opportunity opportunity, OpportunityDetailsRequest details)
    {
        opportunity.Name = details.Name.Trim();
        opportunity.Organisation = details.Organisation.Trim();
        opportunity.Service = details.Service;
        opportunity.Market = Clean(details.Market)?.ToUpperInvariant();
        opportunity.City = Clean(details.City);
        opportunity.IntroducedBy = Clean(details.IntroducedBy);
    }

    private static void SetNextStep(Opportunity opportunity, OpportunityNextStepRequest? step)
        => (opportunity.NextStep, opportunity.NextStepOn) = (Clean(step?.Text), step?.On);

    private void RecordNextStep(Opportunity opportunity, OpportunityNextStepRequest step, UserAccess actor, DateTime now)
    {
        var before = (opportunity.NextStep, opportunity.NextStepOn);
        SetNextStep(opportunity, step);
        if ((opportunity.NextStep, opportunity.NextStepOn) != before)
        {
            Record(opportunity, Entry(actor, now, OpportunityEventKind.NextStep, text: OpportunityRules.NextStepText(opportunity.NextStep, opportunity.NextStepOn)));
        }
    }

    /// <summary>Puts it at <paramref name="stage"/> and says so in its history. Closing it leaves nothing to do next; opening it again takes back what closing set.</summary>
    private void MoveTo(Opportunity opportunity, OpportunityStage stage, UserAccess actor, DateTime now, string? text)
    {
        Record(opportunity, Entry(actor, now, OpportunityEventKind.Moved, opportunity.Stage, stage, text));
        opportunity.Stage = stage;
        opportunity.StageSince = now;
        opportunity.UpdatedAt = now;
        if (OpportunityRules.IsOpen(stage))
        {
            (opportunity.ClosedAt, opportunity.ClientId) = (null, null);
        }
        else
        {
            opportunity.ClosedAt = now;
            (opportunity.NextStep, opportunity.NextStepOn) = (null, null);
        }
    }

    private void Record(Opportunity opportunity, OpportunityEvent entry)
    {
        entry.OpportunityId = opportunity.Id;
        opportunities.Add(entry);
    }

    private static OpportunityEvent Entry(
        UserAccess actor, DateTime now, OpportunityEventKind kind, OpportunityStage? from = null, OpportunityStage? to = null, string? text = null)
        => new() { Kind = kind, FromStage = from, ToStage = to, Text = text, ById = actor.UserId, CreatedAt = now };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool MaySee(UserAccess actor, string clientDomain) => actor.Has(PermissionCodes.ClientView) && actor.CanSee(clientDomain);

    private static OpportunityStageCountsResponse Counts(IReadOnlyDictionary<OpportunityStage, int> counts) => new(
        counts.GetValueOrDefault(OpportunityStage.Research), counts.GetValueOrDefault(OpportunityStage.Contacted),
        counts.GetValueOrDefault(OpportunityStage.Meeting), counts.GetValueOrDefault(OpportunityStage.Proposal),
        counts.GetValueOrDefault(OpportunityStage.Won));

    private static PersonRefResponse Person(IReadOnlyDictionary<long, string> names, long id) => new(id, names.GetValueOrDefault(id, string.Empty));

    private static OpportunityRowResponse Row(Opportunity o, IReadOnlyDictionary<long, string> names, DateOnly today) => new(
        o.Id, o.Name, o.Organisation, o.Service, o.Market, o.City, o.Source, o.Stage, o.StageSince, Person(names, o.OwnerId), o.NextStep, o.NextStepOn,
        OpportunityRules.IsLate(o.Stage, o.NextStepOn, today), o.LostReason, o.ClosedAt);

    private async Task CheckContactAsync(Opportunity o, CancellationToken cancellationToken)
    {
        var lostFrom = o.Stage == OpportunityStage.Lost ? LostFrom(await opportunities.HistoryAsync(o.Id, cancellationToken)) : null;
        OpportunityRules.CheckContact(o.Stage, lostFrom, o.Source).ThrowIfDenied();
    }

    /// <summary>The stage it was last lost from, in a history that is newest first.</summary>
    private static OpportunityStage? LostFrom(IReadOnlyList<OpportunityEvent> history)
        => history.FirstOrDefault(e => e.ToStage == OpportunityStage.Lost)?.FromStage;

    private async Task<OpportunityResponse> DescribeAsync(UserAccess actor, Opportunity o, CancellationToken cancellationToken)
    {
        var history = await opportunities.HistoryAsync(o.Id, cancellationToken);
        var names = await leads.NamesAsync(history.Select(e => e.ById).Append(o.OwnerId).Append(o.CreatedById).Distinct().ToList(), cancellationToken);
        var sameCompany = await opportunities.OpenForAsync(o.Organisation, o.Id, cancellationToken);
        return new OpportunityResponse(
            Row(o, names, clock.CompanyToday),
            o.IntroducedBy,
            OpportunityOrigins.Of(o, actor),
            (o.ContactName ?? o.ContactRole ?? o.ContactEmail ?? o.ContactPhone) is null
                ? null
                : new OpportunityContactResponse(o.ContactName, o.ContactRole, o.ContactEmail, o.ContactPhone,
                    OpportunityRules.ContactDeletedAt(o.Stage, o.ClosedAt) is { } deletedAt ? clock.ToCompanyDate(deletedAt) : null),
            OpportunityRules.CheckContact(o.Stage, LostFrom(history), o.Source) is null,
            await ClientAsync(actor, o, cancellationToken),
            sameCompany.Select(s => new OpportunityRefResponse(s.Id, s.Name, s.Stage)).ToList(),
            history.Select(e => new OpportunityEventResponse(e.Id, e.Kind, e.FromStage, e.ToStage, e.Text, Person(names, e.ById), e.CreatedAt)).ToList(),
            Person(names, o.CreatedById),
            o.CreatedAt,
            o.UpdatedAt);
    }

    /// <summary>The client it became, named only to someone who may see it. A client deleted since is none.</summary>
    private async Task<OpportunityClientResponse?> ClientAsync(UserAccess actor, Opportunity o, CancellationToken cancellationToken)
    {
        if (o.ClientId is not { } clientId || (await leads.MatchedClientsAsync([clientId], cancellationToken)).GetValueOrDefault(clientId) is not { } client)
        {
            return null;
        }

        return MaySee(actor, client.DomainCode)
            ? new OpportunityClientResponse(client.Id, string.IsNullOrWhiteSpace(client.Organisation) ? client.Name : $"{client.Name} ({client.Organisation})")
            : new OpportunityClientResponse(null, null);
    }
}
