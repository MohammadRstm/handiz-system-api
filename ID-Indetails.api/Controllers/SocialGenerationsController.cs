using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.AspNetCore.Mvc;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// Making videos and pictures from library pictures with Higgsfield: a short video of a picture, a move from one picture
/// to another, a picture in another light, a room furnished. What is made lands in the library. Reading needs any of the
/// area's permissions; making and its prices need <c>social:manage</c>. The month's spending is held to a cap, set
/// from the app by holders of <c>higgsfield_budget:manage</c> (else <c>Social:Higgsfield:MonthlyCapUsd</c>). See
/// docs/social-media.md, "Made with Higgsfield" and "Spending and the cap".
/// </summary>
[ApiController]
[Route("api/social/generations")]
public sealed class SocialGenerationsController(ISocialGenerationService generations, ICurrentUser currentUser) : ControllerBase
{
    /// <summary>The newest jobs, what can be made, and the month's spending for those who see prices.</summary>
    [HttpGet]
    [HasAnyPermission(PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish)]
    public Task<SocialGenerationsResponse> List(CancellationToken cancellationToken) => generations.ListAsync(cancellationToken);

    /// <summary>What making it would cost, and whether it fits the month's cap.</summary>
    [HttpGet("estimate")]
    [HasPermission(PermissionCodes.SocialManage)]
    public Task<SocialGenerationEstimateResponse> Estimate([FromQuery] SocialGenerationEstimateQuery query, CancellationToken cancellationToken)
        => generations.EstimateAsync(query, cancellationToken);

    /// <summary>This month's spending against its cap, where it went, the last 12 months and every cap set.</summary>
    [HttpGet("budget")]
    [HasPermission(PermissionCodes.HiggsfieldBudgetManage)]
    public Task<HiggsfieldBudgetResponse> Budget(CancellationToken cancellationToken) => generations.BudgetAsync(cancellationToken);

    /// <summary>Sets the monthly cap from this month on. It is kept, never edited; jobs already asked for go on.</summary>
    [HttpPost("budget/caps")]
    [HasPermission(PermissionCodes.HiggsfieldBudgetManage)]
    public async Task<ActionResult<HiggsfieldBudgetResponse>> SetCap(SetHiggsfieldCapRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await generations.SetCapAsync(currentUser.Id, request, cancellationToken));

    [HttpGet("{id:long}")]
    [HasAnyPermission(PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish)]
    public Task<SocialGenerationResponse> Get(long id, CancellationToken cancellationToken) => generations.GetAsync(id, cancellationToken);

    /// <summary>
    /// Asks for something to be made. It is made in the background and lands in the library; whoever asked is told when
    /// it is done. <c>422 social_generation_cap_exceeded</c> past the month's cap.
    /// </summary>
    [HttpPost]
    [HasPermission(PermissionCodes.SocialManage)]
    public async Task<ActionResult<SocialGenerationResponse>> Create(CreateSocialGenerationRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await generations.CreateAsync(request, cancellationToken));
}
