using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.DTO.Response.Opportunities;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.LeadSearch.Abstraction;
using ID_Indetails.api.Repositories.Social.Abstraction;

namespace ID_Indetails.api.Services.Opportunities.Implementation;

/// <summary>
/// The record an opportunity is made from: a Lead Search lead, a website enquiry or an ad lead. Making one from a record
/// needs that record's own permission, and so does being told which record it was.
/// </summary>
public sealed class OpportunityOrigins(ILeadSearchRepository leads, ISocialOutcomesRepository enquiries, ISocialAdsRepository ads)
{
    /// <summary>
    /// Ties <paramref name="opportunity"/> to the record the request names and returns its source, or null when it is
    /// added by hand. A lead is shortlisted; an enquiry's or ad lead's own contact details are kept.
    /// </summary>
    public async Task<OpportunitySource?> StartFromAsync(
        Opportunity opportunity, CreateOpportunityRequest request, UserAccess actor, CancellationToken cancellationToken)
    {
        if (request.LeadId is { } leadId)
        {
            actor.Require(PermissionCodes.LeadSearchView);
            var lead = await leads.GetLeadAsync(leadId, forUpdate: true, cancellationToken) ?? throw new NotFoundException("Lead not found.");
            if (lead.Status != LeadStatus.Shortlisted)
            {
                (lead.Status, lead.DecidedById, lead.DecidedAt, lead.UpdatedAt) =
                    (LeadStatus.Shortlisted, actor.UserId, opportunity.CreatedAt, opportunity.CreatedAt);
            }

            (opportunity.LeadId, opportunity.Source) = (lead.Id, OpportunitySource.LeadSearch);
            return opportunity.Source;
        }

        if (request.WebsiteEnquiryId is { } enquiryId)
        {
            actor.Require(PermissionCodes.SocialEnquiriesView);
            var enquiry = await enquiries.GetEnquiryAsync(enquiryId, cancellationToken: cancellationToken)
                ?? throw new NotFoundException("That enquiry doesn't exist.");
            (opportunity.WebsiteEnquiryId, opportunity.Source) = (enquiry.Id, OpportunitySource.Enquiry);
            (opportunity.ContactName, opportunity.ContactEmail, opportunity.ContactPhone) = (enquiry.Name, enquiry.Email, enquiry.Phone);
            return opportunity.Source;
        }

        if (request.SocialLeadId is { } adLeadId)
        {
            actor.Require(PermissionCodes.SocialLeadsView);
            var adLead = await ads.GetLeadAsync(adLeadId, cancellationToken: cancellationToken) ?? throw new NotFoundException("That lead doesn't exist.");
            (opportunity.SocialLeadId, opportunity.Source) = (adLead.Id, OpportunitySource.LeadAd);
            (opportunity.ContactName, opportunity.ContactEmail, opportunity.ContactPhone) = (adLead.FullName, adLead.Email, adLead.Phone);
            return opportunity.Source;
        }

        return null;
    }

    /// <summary>
    /// Marks the enquiry or ad lead it was made from as having become <paramref name="clientId"/>, unless it already
    /// became a client. Returns the tag of the link an enquiry arrived by.
    /// </summary>
    public async Task<string?> BecameClientAsync(Opportunity opportunity, long clientId, UserAccess actor, DateTime now, CancellationToken cancellationToken)
    {
        if (opportunity.WebsiteEnquiryId is { } enquiryId
            && await enquiries.GetEnquiryAsync(enquiryId, forUpdate: true, cancellationToken) is { } enquiry)
        {
            if (enquiry.ClientId is null)
            {
                (enquiry.Status, enquiry.ClientId, enquiry.HandledById, enquiry.HandledAt) = (SocialLeadStatus.BecameClient, clientId, actor.UserId, now);
            }

            return enquiry.Source;
        }

        if (opportunity.SocialLeadId is { } adLeadId
            && await ads.GetLeadAsync(adLeadId, forUpdate: true, cancellationToken) is { ClientId: null } adLead)
        {
            (adLead.Status, adLead.ClientId, adLead.HandledById, adLead.HandledAt) = (SocialLeadStatus.BecameClient, clientId, actor.UserId, now);
        }

        return null;
    }

    /// <summary>The record it was made from, for someone who may see it. An enquiry deleted since is none.</summary>
    public static OpportunityOriginResponse? Of(Opportunity opportunity, UserAccess actor) => opportunity switch
    {
        { LeadId: { } id } when actor.Has(PermissionCodes.LeadSearchView) => new(OpportunitySource.LeadSearch, id),
        { WebsiteEnquiryId: { } id } when actor.Has(PermissionCodes.SocialEnquiriesView) => new(OpportunitySource.Enquiry, id),
        { SocialLeadId: { } id } when actor.Has(PermissionCodes.SocialLeadsView) => new(OpportunitySource.LeadAd, id),
        _ => null,
    };

    public static ConflictException Exists(CreateOpportunityRequest request) => new(ErrorCodes.OpportunityExists, request switch
    {
        { LeadId: not null } => "This lead already has an opportunity.",
        { WebsiteEnquiryId: not null } => "This enquiry already has an opportunity.",
        _ => "This ad lead already has an opportunity.",
    });
}
