using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.AspNetCore.Mvc;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// Social media posts. Reading needs any of the area's permissions; writing drafts, sending them for approval and
/// taking them back need <c>social:manage</c>; setting a time, sending a post out, sending it back to its writer,
/// sending failed places again and settling an unknown one need <c>social:publish</c>. See docs/social-media.md,
/// "Posts" and "Approval and scheduling".
/// </summary>
[ApiController]
[Route("api/social/posts")]
public sealed class SocialPostsController(
    ISocialPostService posts, ISocialPostPictureService pictures, ISocialPostVideoService videos, ISocialNoticeService notices) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish)]
    public Task<SocialPostsResponse> List([FromQuery] SocialPostsQuery query, CancellationToken cancellationToken)
        => posts.ListAsync(query, cancellationToken);

    /// <summary>The accounts a post can go to, what the platforms take, and the kinds of content in use.</summary>
    [HttpGet("options")]
    [HasAnyPermission(PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish)]
    public Task<SocialPostOptionsResponse> Options(CancellationToken cancellationToken) => posts.OptionsAsync(cancellationToken);

    [HttpGet("{id:long}")]
    [HasAnyPermission(PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish)]
    public Task<SocialPostResponse> Get(long id, CancellationToken cancellationToken) => posts.GetAsync(id, cancellationToken);

    [HttpPost]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<ActionResult<SocialPostResponse>> Create(SocialPostRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await posts.CreateAsync(request, cancellationToken));

    [HttpPut("{id:long}")]
    [HasPermission(PermissionCodes.SocialManage)]
    public Task<SocialPostResponse> Update(long id, SocialPostRequest request, CancellationToken cancellationToken)
        => posts.UpdateAsync(id, request, cancellationToken);

    /// <summary>
    /// Whether Instagram is told the post was made with AI. On by default when a picture was made with Higgsfield; taking
    /// it off is allowed, and the post then carries a warning.
    /// </summary>
    [HttpPut("{id:long}/ai-label")]
    [HasPermission(PermissionCodes.SocialManage)]
    public Task<SocialPostResponse> SetAiLabel(long id, SetSocialAiLabelRequest request, CancellationToken cancellationToken)
        => posts.SetAiLabelAsync(id, request, cancellationToken);

    [HttpDelete("{id:long}")]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        await posts.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    /// <summary>A picture's ready file for a shape (<c>feed</c> or <c>vertical</c>), with the editor's saved state to carry on from.</summary>
    [HttpGet("{id:long}/media/{mediaId:long}/renders/{shape}")]
    [HasAnyPermission(PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish)]
    public Task<SocialRenderDetailResponse> GetRender(long id, long mediaId, SocialShape shape, CancellationToken cancellationToken)
        => pictures.GetAsync(id, mediaId, shape, cancellationToken);

    /// <summary>
    /// Keeps what the image editor made as a picture's ready file for a shape: the multipart field <c>file</c> (a JPEG
    /// or PNG of that shape, up to 20 MB) and, optionally, <c>designState</c> (the editor's own saved state, as JSON).
    /// </summary>
    [HttpPut("{id:long}/media/{mediaId:long}/renders/{shape}")]
    [HasPermission(PermissionCodes.SocialManage)]
    [RequestSizeLimit(SocialPostRules.MaxEditedBytes + (1024 * 1024))]
    public async Task<SocialPostResponse> SaveRender(
        long id, long mediaId, SocialShape shape, IFormFile file, [FromForm] string? designState, CancellationToken cancellationToken)
    {
        await using var picture = file.OpenReadStream();
        await pictures.SaveAsync(id, mediaId, shape, picture, designState, cancellationToken);
        return await posts.GetAsync(id, cancellationToken);
    }

    /// <summary>Drops a picture's ready file for a shape, so it is fitted automatically again.</summary>
    [HttpDelete("{id:long}/media/{mediaId:long}/renders/{shape}")]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<SocialPostResponse> RemoveRender(long id, long mediaId, SocialShape shape, CancellationToken cancellationToken)
    {
        await pictures.RemoveAsync(id, mediaId, shape, cancellationToken);
        return await posts.GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Cuts a post's video for a reel or a story: the part kept, whether it fills the frame, its cover, a title and the
    /// logo. The file is made in the background; the post says when it is ready.
    /// </summary>
    [HttpPut("{id:long}/media/{mediaId:long}/video")]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<SocialPostResponse> SaveVideo(long id, long mediaId, SocialVideoCutRequest request, CancellationToken cancellationToken)
    {
        await videos.SaveAsync(id, mediaId, request, cancellationToken);
        return await posts.GetAsync(id, cancellationToken);
    }

    /// <summary>Drops a video's cut, so it goes out whole again.</summary>
    [HttpDelete("{id:long}/media/{mediaId:long}/video")]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<SocialPostResponse> RemoveVideo(long id, long mediaId, CancellationToken cancellationToken)
    {
        await videos.RemoveAsync(id, mediaId, cancellationToken);
        return await posts.GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Gives up to 12 posts their time without an approval. The area's own admins and the super admins are told, and
    /// any of them can move the posts back to drafts. It is what Proton does when it is asked to schedule.
    /// </summary>
    [HttpPost("schedule-with-notice")]
    [HasPermission(PermissionCodes.SocialManage)]
    public Task<SocialNoticeScheduleResponse> ScheduleWithNotice(ScheduleSocialPostsWithNoticeRequest request, CancellationToken cancellationToken)
        => notices.ScheduleAsync(request, cancellationToken);

    /// <summary>Sends a post for approval, with the time its writer would like it to go out, if any.</summary>
    [HttpPost("{id:long}/submit")]
    [HasPermission(PermissionCodes.SocialManage)]
    public Task<SocialPostResponse> Submit(long id, SubmitSocialPostRequest request, CancellationToken cancellationToken)
        => posts.SubmitAsync(id, request, cancellationToken);

    /// <summary>Moves a post that waits for approval, or is scheduled, back to drafts.</summary>
    [HttpPost("{id:long}/withdraw")]
    [HasPermission(PermissionCodes.SocialManage)]
    public Task<SocialPostResponse> Withdraw(long id, CancellationToken cancellationToken) => posts.WithdrawAsync(id, cancellationToken);

    /// <summary>Approves a post to go out at a time, or gives a scheduled one another time.</summary>
    [HttpPost("{id:long}/schedule")]
    [HasPermission(PermissionCodes.SocialPublish)]
    public Task<SocialPostResponse> Schedule(long id, ScheduleSocialPostRequest request, CancellationToken cancellationToken)
        => posts.ScheduleAsync(id, request, cancellationToken);

    /// <summary>Sends a post that waits for approval back to its writer, with a note.</summary>
    [HttpPost("{id:long}/return")]
    [HasPermission(PermissionCodes.SocialPublish)]
    public Task<SocialPostResponse> Return(long id, ReturnSocialPostRequest request, CancellationToken cancellationToken)
        => posts.ReturnAsync(id, request, cancellationToken);

    /// <summary>Sends a post out now, once it passes the checks.</summary>
    [HttpPost("{id:long}/publish")]
    [HasPermission(PermissionCodes.SocialPublish)]
    public Task<SocialPostResponse> PublishNow(long id, CancellationToken cancellationToken) => posts.PublishNowAsync(id, cancellationToken);

    /// <summary>Sends again the places that failed.</summary>
    [HttpPost("{id:long}/retry")]
    [HasPermission(PermissionCodes.SocialPublish)]
    public Task<SocialPostResponse> Retry(long id, CancellationToken cancellationToken) => posts.RetryAsync(id, cancellationToken);

    /// <summary>Says what became of a place nobody could tell had gone out.</summary>
    [HttpPost("{id:long}/targets/{targetId:long}/resolve")]
    [HasPermission(PermissionCodes.SocialPublish)]
    public Task<SocialPostResponse> ResolveTarget(long id, long targetId, ResolveSocialTargetRequest request, CancellationToken cancellationToken)
        => posts.ResolveTargetAsync(id, targetId, request, cancellationToken);
}
