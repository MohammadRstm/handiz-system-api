using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Social.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Prompts saved for Higgsfield (docs/social-media.md, "Your own prompt"). Nothing is saved on its own: a person saves a
/// prompt by choice, under a name unique within its recipe. Anyone who makes media (<c>social:manage</c>) may save,
/// change or delete any of them; a job keeps its own copy of the text, so neither touches what was made.
/// </summary>
public sealed class SocialPromptService(
    ISocialPromptRepository prompts,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IClock clock) : ISocialPromptService
{
    public async Task<IReadOnlyList<SocialPromptResponse>> ListAsync(SocialPromptQuery query, CancellationToken cancellationToken = default)
        => [.. (await prompts.ListAsync(query.Kind, cancellationToken)).Select(ToResponse)];

    public async Task<SocialPromptResponse> CreateAsync(CreateSocialPromptRequest request, CancellationToken cancellationToken = default)
    {
        var kind = request.Kind!.Value;
        var name = request.Name.Trim();
        await EnsureNameFreeAsync(kind, name, null, cancellationToken);

        var prompt = new SocialPrompt
        {
            Kind = kind,
            Name = name,
            Text = request.Text.Trim(),
            CreatedById = currentUser.Id,
            CreatedAt = clock.UtcNow,
        };
        prompts.Add(prompt);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(prompt.Id, cancellationToken);
    }

    public async Task<SocialPromptResponse> UpdateAsync(long id, UpdateSocialPromptRequest request, CancellationToken cancellationToken = default)
    {
        var prompt = await FindAsync(id, cancellationToken);
        var name = request.Name.Trim();
        await EnsureNameFreeAsync(prompt.Kind, name, id, cancellationToken);

        prompt.Name = name;
        prompt.Text = request.Text.Trim();
        prompt.UpdatedAt = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        prompts.Remove(await FindAsync(id, cancellationToken));
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<SocialPromptResponse> GetAsync(long id, CancellationToken cancellationToken = default)
        => ToResponse(await prompts.GetRowAsync(id, cancellationToken) ?? throw new NotFoundException("Saved prompt not found."));

    private async Task<SocialPrompt> FindAsync(long id, CancellationToken cancellationToken)
        => await prompts.GetForUpdateAsync(id, cancellationToken) ?? throw new NotFoundException("Saved prompt not found.");

    private async Task EnsureNameFreeAsync(SocialGenerationKind kind, string name, long? exceptId, CancellationToken cancellationToken)
    {
        if (await prompts.NameTakenAsync(kind, name, exceptId, cancellationToken))
        {
            throw new ConflictException(ErrorCodes.SocialPromptNameTaken, "There is already a saved prompt with this name for this recipe.");
        }
    }

    private static SocialPromptResponse ToResponse(SocialPromptRow row)
    {
        var p = row.Prompt;
        return new SocialPromptResponse(p.Id, p.Kind, p.Name, p.Text, new PersonRefResponse(p.CreatedById, row.CreatedByName ?? string.Empty), p.CreatedAt, p.UpdatedAt);
    }
}
