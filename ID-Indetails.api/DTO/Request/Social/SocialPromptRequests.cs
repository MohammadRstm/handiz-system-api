using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Request.Social;

/// <summary>The saved prompts of one recipe, or of every one: <c>?kind=relight</c>.</summary>
public sealed record SocialPromptQuery
{
    public SocialGenerationKind? Kind { get; init; }
}

/// <summary>Saves a prompt for one recipe, under a name unique within it.</summary>
public sealed record CreateSocialPromptRequest
{
    public SocialGenerationKind? Kind { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>What to make, at most 1,000 characters. The line that keeps the building is added when it is used.</summary>
    public string Text { get; init; } = string.Empty;
}

/// <summary>A saved prompt's new name and text; its recipe stays.</summary>
public sealed record UpdateSocialPromptRequest
{
    public string Name { get; init; } = string.Empty;

    public string Text { get; init; } = string.Empty;
}
