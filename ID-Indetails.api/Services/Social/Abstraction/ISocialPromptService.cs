using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;

namespace ID_Indetails.api.Services.Social.Abstraction;

/// <summary>Prompts people saved for Higgsfield, to pick again in the Make window or through Proton.</summary>
public interface ISocialPromptService
{
    Task<IReadOnlyList<SocialPromptResponse>> ListAsync(SocialPromptQuery query, CancellationToken cancellationToken = default);

    Task<SocialPromptResponse> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<SocialPromptResponse> CreateAsync(CreateSocialPromptRequest request, CancellationToken cancellationToken = default);

    Task<SocialPromptResponse> UpdateAsync(long id, UpdateSocialPromptRequest request, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}
