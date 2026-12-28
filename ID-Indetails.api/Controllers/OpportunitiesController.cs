using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.DTO.Response.Opportunities;
using ID_Indetails.api.Services.Opportunities.Abstraction;
using Microsoft.AspNetCore.Mvc;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// The opportunity board: the work the company is trying to win. Reading needs <c>opportunity:view</c>; every change
/// needs <c>opportunity:manage</c>. See docs/lead-search.md, "Opportunities".
/// </summary>
[ApiController]
[Route("api/opportunities")]
public sealed class OpportunitiesController(IOpportunityService opportunities) : ControllerBase
{
    [HttpGet]
    [HasPermission(PermissionCodes.OpportunityView)]
    public Task<OpportunitiesResponse> List([FromQuery] OpportunitiesQuery query, CancellationToken cancellationToken)
        => opportunities.ListAsync(query, cancellationToken);

    /// <summary>Where the open ones stand, how many are late, and how many reached each stage this month.</summary>
    [HttpGet("summary")]
    [HasPermission(PermissionCodes.OpportunityView)]
    public Task<OpportunitySummaryResponse> Summary(CancellationToken cancellationToken) => opportunities.SummaryAsync(cancellationToken);

    /// <summary>The people who may own one: everyone who can see the board.</summary>
    [HttpGet("owners")]
    [HasPermission(PermissionCodes.OpportunityView)]
    public Task<OpportunityOwnersResponse> Owners(CancellationToken cancellationToken) => opportunities.OwnersAsync(cancellationToken);

    [HttpGet("{id:long}")]
    [HasPermission(PermissionCodes.OpportunityView)]
    public Task<OpportunityResponse> Get(long id, CancellationToken cancellationToken) => opportunities.GetAsync(id, cancellationToken);

    /// <summary>Adds one by hand, or from a lead, a website enquiry or an ad lead, which needs that record's own permission.</summary>
    [HttpPost]
    [HasPermission(PermissionCodes.OpportunityManage)]
    public async Task<ActionResult<OpportunityResponse>> Create(CreateOpportunityRequest request, CancellationToken cancellationToken)
    {
        var created = await opportunities.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Summary.Id }, created);
    }

    [HttpPatch("{id:long}")]
    [HasPermission(PermissionCodes.OpportunityManage)]
    public Task<OpportunityResponse> Update(long id, UpdateOpportunityRequest request, CancellationToken cancellationToken)
        => opportunities.UpdateAsync(id, request, cancellationToken);

    /// <summary>Moves it to another open stage, loses it with a reason, or opens a closed one again. Winning is <c>win</c>.</summary>
    [HttpPost("{id:long}/move")]
    [HasPermission(PermissionCodes.OpportunityManage)]
    public Task<OpportunityResponse> Move(long id, MoveOpportunityRequest request, CancellationToken cancellationToken)
        => opportunities.MoveAsync(id, request, cancellationToken);

    [HttpPost("{id:long}/notes")]
    [HasPermission(PermissionCodes.OpportunityManage)]
    public Task<OpportunityResponse> AddNote(long id, AddOpportunityNoteRequest request, CancellationToken cancellationToken)
        => opportunities.AddNoteAsync(id, request, cancellationToken);

    /// <summary>The person to talk to. Refused while nobody has been contacted, unless they wrote to the company first.</summary>
    [HttpPut("{id:long}/contact")]
    [HasPermission(PermissionCodes.OpportunityManage)]
    public Task<OpportunityResponse> SetContact(long id, OpportunityContactRequest request, CancellationToken cancellationToken)
        => opportunities.SetContactAsync(id, request, cancellationToken);

    /// <summary>Won, with the client it became: one the caller can see, new or already there.</summary>
    [HttpPost("{id:long}/win")]
    [HasPermission(PermissionCodes.OpportunityManage)]
    public Task<OpportunityResponse> Win(long id, WinOpportunityRequest request, CancellationToken cancellationToken)
        => opportunities.WinAsync(id, request, cancellationToken);

    /// <summary>Deletes it with its history, for good.</summary>
    [HttpDelete("{id:long}")]
    [HasPermission(PermissionCodes.OpportunityManage)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        await opportunities.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
