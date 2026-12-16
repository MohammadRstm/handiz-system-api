using ID_Indetails.api.Business.Social;

namespace ID_Indetails.api.Services.Social.Abstraction;

/// <summary>Where a Higgsfield request stands, and the file it made once completed.</summary>
/// <param name="Status">Higgsfield's own word: <c>queued</c>, <c>in_progress</c>, <c>completed</c>, <c>failed</c>, <c>nsfw</c> or <c>canceled</c>.</param>
public sealed record HiggsfieldJob(string Status, string? OutputUrl, string? Error);

/// <summary>Higgsfield's queue for the account is full: send again after <see cref="RetryAfter"/>.</summary>
public sealed class HiggsfieldBusyException(TimeSpan retryAfter) : Exception("Higgsfield's queue is full.")
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}

/// <summary>Higgsfield refused a request: its balance is empty, or it doesn't take what was sent. <see cref="Exception.Message"/> is safe to show.</summary>
public sealed class HiggsfieldRefusedException(string message) : Exception(message);

/// <summary>
/// Higgsfield's API, as the Social media area uses it. A call that can't be made, times out or meets a failing
/// Higgsfield throws <c>ServiceUnavailableException</c> (<c>social_generation_unavailable</c>). The tests use a fake and
/// never call Higgsfield.
/// </summary>
public interface IHiggsfieldClient
{
    /// <summary>What the request would cost, in USD.</summary>
    Task<decimal> EstimateAsync(HiggsfieldRequest request, CancellationToken cancellationToken = default);

    /// <summary>Sends a request. The same <paramref name="key"/> sent again is the same request, made and charged once. Returns Higgsfield's id of it.</summary>
    Task<string> SubmitAsync(HiggsfieldRequest request, Guid key, CancellationToken cancellationToken = default);

    Task<HiggsfieldJob> StatusAsync(string requestId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads a made file into <paramref name="destination"/>: over https from an allowed host only, never following
    /// a redirect, and refused past <paramref name="maxBytes"/>.
    /// </summary>
    Task DownloadAsync(string url, Stream destination, long maxBytes, CancellationToken cancellationToken = default);

    /// <summary>Deletes a request's files and prompt at Higgsfield. Nothing happens when it is already gone.</summary>
    Task DeleteAsync(string requestId, CancellationToken cancellationToken = default);
}
