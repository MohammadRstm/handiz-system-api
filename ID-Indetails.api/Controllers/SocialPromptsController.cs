using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.AspNetCore.Mvc;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// Prompts people saved for Higgsfield, one recipe each, to pick again when making media. Everyone in social media sees
/// them; whoever makes media (<c>social:manage</c>) saves, changes and deletes them. See docs/social-media.md,
/// "Your own prompt".
/// </summary>
[ApiController]
[Route("api/social/prompts")]
public sealed class SocialPromptsController(ISocialPromptService prompts) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish)]
    public Task<IReadOnlyList<SocialPromptResponse>> List([FromQuery] SocialPromptQuery query, CancellationToken cancellationToken)
        => prompts.ListAsync(query, cancellationToken);

    /// <summary>Saves a prompt (<c>409 social_prompt_name_taken</c> when its recipe has one of that name, whatever its case).</summary>
    [HttpPost]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<ActionResult<SocialPromptResponse>> Create(CreateSocialPromptRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await prompts.CreateAsync(request, cancellationToken));

    /// <summary>A saved prompt's new name and text. Media already made from it keeps the text it was sent.</summary>
    [HttpPut("{id:long}")]
    [HasPermission(PermissionCodes.SocialManage)]
    public Task<SocialPromptResponse> Update(long id, UpdateSocialPromptRequest request, CancellationToken cancellationToken)
        => prompts.UpdateAsync(id, request, cancellationToken);

    [HttpDelete("{id:long}")]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        await prompts.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
