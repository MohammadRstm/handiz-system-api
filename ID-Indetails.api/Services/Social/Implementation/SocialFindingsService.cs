using ID_Indetails.api.Business.Social;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// The Overview's findings (docs/social-media.md, "Findings"): the Overview, Content and Publishing answers of the same
/// span handed to <see cref="SocialFindingRules"/>, so a finding can never disagree with the tab it points at.
/// </summary>
public sealed class SocialFindingsService(ISocialAnalyticsWorkspaceService workspace, ISocialAudienceService audience) : ISocialFindingsService
{
    public async Task<SocialFindingsResponse> GetAsync(SocialAnalyticsQuery query, CancellationToken cancellationToken = default)
    {
        var overview = await workspace.GetOverviewAsync(query, cancellationToken);
        var content = await workspace.GetContentAsync(query, cancellationToken);
        var publishing = await audience.GetPublishingAsync(query, cancellationToken);
        // figures nobody has read, or read too long ago to trust, carry no finding
        var found = overview is { Configured: true, LastReadAt: not null } ? SocialFindingRules.Of(overview, content, publishing) : [];
        return new SocialFindingsResponse(
            overview.From, overview.To, overview.Configured, overview.LastReadAt, overview.Stale,
            found.Select(f => new SocialFindingResponse(
                f.Kind, f.Tone, f.Code, f.Platform, f.What, f.Why, f.Do, f.Figures.Select(x => new SocialFindingFigureResponse(x.Label, x.Value)).ToList(),
                (f.Bars ?? []).Select(b => new SocialFindingBarResponse(b.Label, b.Value, b.Text)).ToList(), f.Sample, f.Confidence, f.Action, f.PostId, f.TargetId)).ToList());
    }
}
