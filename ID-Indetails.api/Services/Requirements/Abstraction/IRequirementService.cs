using ID_Indetails.api.DTO.Request.Requirements;
using ID_Indetails.api.DTO.Response.Requirements;

namespace ID_Indetails.api.Services.Requirements.Abstraction;

public interface IRequirementService
{
    Task<RequirementListResponse> ListAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>One requirement and its project, as the project's list shows it to the caller: not found where that list isn't theirs.</summary>
    Task<RequirementOnProject> GetAsync(long requirementId, CancellationToken cancellationToken = default);

    /// <summary>The caller's own open requirements across every project they can see.</summary>
    Task<MyRequirementsResponse> ListMineAsync(CancellationToken cancellationToken = default);

    /// <summary>The work the caller handed out: the requirements they added for others, and where each stands.</summary>
    Task<HandedOutResponse> HandedOutAsync(HandedOutQuery query, CancellationToken cancellationToken = default);

    Task<RequirementResponse> CreateAsync(long projectId, SaveRequirementRequest request, CancellationToken cancellationToken = default);

    Task<RequirementResponse> UpdateAsync(long projectId, long requirementId, SaveRequirementRequest request, CancellationToken cancellationToken = default);

    /// <summary>Ticks or unticks a requirement. Asking for the state it is already in changes nothing.</summary>
    Task<RequirementResponse> SetDoneAsync(long projectId, long requirementId, bool done, CancellationToken cancellationToken = default);

    Task DeleteAsync(long projectId, long requirementId, CancellationToken cancellationToken = default);
}

/// <summary>A requirement with the project it is on.</summary>
public sealed record RequirementOnProject(long ProjectId, RequirementResponse Requirement);
