using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Social.Abstraction;

/// <summary>A saved prompt and the name of whoever saved it.</summary>
public sealed record SocialPromptRow(SocialPrompt Prompt, string? CreatedByName);

public interface ISocialPromptRepository
{
    /// <summary>One recipe's, or every one's, by recipe then name. Untracked.</summary>
    Task<IReadOnlyList<SocialPromptRow>> ListAsync(SocialGenerationKind? kind, CancellationToken cancellationToken = default);

    /// <summary>Untracked.</summary>
    Task<SocialPromptRow?> GetRowAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Tracked.</summary>
    Task<SocialPrompt?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Whether another prompt of the recipe has this name, in any case.</summary>
    Task<bool> NameTakenAsync(SocialGenerationKind kind, string name, long? exceptId, CancellationToken cancellationToken = default);

    void Add(SocialPrompt prompt);

    void Remove(SocialPrompt prompt);
}
