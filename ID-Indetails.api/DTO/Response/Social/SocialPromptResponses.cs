using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Social;

/// <summary>A prompt someone saved for Higgsfield, for anyone who makes media to pick again.</summary>
public sealed record SocialPromptResponse(
    long Id,
    SocialGenerationKind Kind,
    string Name,
    string Text,
    PersonRefResponse CreatedBy,
    DateTime CreatedAt,
    DateTime? UpdatedAt);
