using System.Collections.Concurrent;
using ID_Indetails.api.DTO.Request.Requirements;
using ID_Indetails.api.DTO.Response.Requirements;
using ID_Indetails.api.Services.Requirements.Abstraction;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>What the next changes will meet: each step is given the real write and decides whether and when it runs.</summary>
public sealed class ChangeScript
{
    private readonly ConcurrentQueue<Func<Func<Task<RequirementResponse>>, Task<RequirementResponse>>> _steps = new();

    private int _tried;

    /// <summary>How many times a requirement was asked to be added, whatever came of it.</summary>
    public int Tried => _tried;

    public void Next(Func<Func<Task<RequirementResponse>>, Task<RequirementResponse>> step) => _steps.Enqueue(step);

    /// <summary>The next change is refused before anything is written.</summary>
    public void Refuse(Exception refusal) => Next(_ => throw refusal);

    /// <summary>The next change is written, then this happens: its answer never comes back.</summary>
    public void LoseAnswer(Exception failure) => Next(async write =>
    {
        await write();
        throw failure;
    });

    /// <summary>The next change waits for the returned gate, then is written. A test that fails first never leaves it waiting for good.</summary>
    public TaskCompletionSource Hold()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Next(async write =>
        {
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(30));
            return await write();
        });
        return gate;
    }

    public void Reset()
    {
        _steps.Clear();
        _tried = 0;
    }

    public Task<RequirementResponse> RunAsync(Func<Task<RequirementResponse>> write)
    {
        Interlocked.Increment(ref _tried);
        return _steps.TryDequeue(out var step) ? step(write) : write();
    }
}

/// <summary>
/// The requirement service with <see cref="ChangeScript"/> in front of its one write the tests use, so a change can
/// succeed, be refused, take its time or lose its answer with no real record or outside service involved.
/// </summary>
public sealed class ScriptedRequirements(IRequirementService real, ChangeScript script) : IRequirementService
{
    public Task<RequirementResponse> CreateAsync(long projectId, SaveRequirementRequest request, CancellationToken cancellationToken = default)
        => script.RunAsync(() => real.CreateAsync(projectId, request, cancellationToken));

    public Task<RequirementListResponse> ListAsync(long projectId, CancellationToken cancellationToken = default)
        => real.ListAsync(projectId, cancellationToken);

    public Task<RequirementOnProject> GetAsync(long requirementId, CancellationToken cancellationToken = default)
        => real.GetAsync(requirementId, cancellationToken);

    public Task<MyRequirementsResponse> ListMineAsync(CancellationToken cancellationToken = default) => real.ListMineAsync(cancellationToken);

    public Task<HandedOutResponse> HandedOutAsync(HandedOutQuery query, CancellationToken cancellationToken = default)
        => real.HandedOutAsync(query, cancellationToken);

    public Task<RequirementResponse> UpdateAsync(long projectId, long requirementId, SaveRequirementRequest request, CancellationToken cancellationToken = default)
        => real.UpdateAsync(projectId, requirementId, request, cancellationToken);

    public Task<RequirementResponse> SetDoneAsync(long projectId, long requirementId, bool done, CancellationToken cancellationToken = default)
        => real.SetDoneAsync(projectId, requirementId, done, cancellationToken);

    public Task DeleteAsync(long projectId, long requirementId, CancellationToken cancellationToken = default)
        => real.DeleteAsync(projectId, requirementId, cancellationToken);
}
