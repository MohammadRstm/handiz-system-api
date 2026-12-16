using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>A request Higgsfield was sent, with its key.</summary>
public sealed record FakeHiggsfieldRequest(string Id, HiggsfieldRequest Request, Guid Key);

/// <summary>
/// Higgsfield for the tests: prices, jobs and files set by the test, everything it was asked kept, and switches to be
/// busy, unreachable or refuse. Never the internet, and never money.
/// </summary>
public sealed class FakeHiggsfield : IHiggsfieldClient
{
    private readonly object _lock = new();
    private int _lastId;

    public decimal UsdPerVideoSecond { get; set; } = 0.112m;

    public decimal UsdPerPicture { get; set; } = 0.05m;

    /// <summary>Every request sent, in order; one sent again with the same key isn't added twice.</summary>
    public List<FakeHiggsfieldRequest> Submitted { get; } = [];

    /// <summary>How each request stands, by its id; one not here is still being made.</summary>
    public Dictionary<string, HiggsfieldJob> Jobs { get; } = [];

    /// <summary>The files Higgsfield made, by their link.</summary>
    public Dictionary<string, byte[]> Files { get; } = [];

    public List<string> Deleted { get; } = [];

    public int Estimates { get; private set; }

    /// <summary>Its queue is full: every request is answered 429.</summary>
    public bool Busy { get; set; }

    /// <summary>It can't be reached.</summary>
    public bool Down { get; set; }

    /// <summary>It refuses every request with this reason (an empty balance, say).</summary>
    public string? Refuses { get; set; }

    public void Reset()
    {
        lock (_lock)
        {
            UsdPerVideoSecond = 0.112m;
            UsdPerPicture = 0.05m;
            Submitted.Clear();
            Jobs.Clear();
            Files.Clear();
            Deleted.Clear();
            Estimates = 0;
            Busy = false;
            Down = false;
            Refuses = null;
        }
    }

    /// <summary>Higgsfield finishes a request: its file is at a link on Higgsfield's own host.</summary>
    public void Finish(string requestId, byte[] file, bool video)
    {
        var url = $"https://cdn.higgsfield.ai/{requestId}/{(video ? "result.mp4" : "result.png")}";
        lock (_lock)
        {
            Files[url] = file;
            Jobs[requestId] = new HiggsfieldJob("completed", url, null);
        }
    }

    public Task<decimal> EstimateAsync(HiggsfieldRequest request, CancellationToken cancellationToken = default)
        => Do(() =>
        {
            Estimates++;
            return request.Body["duration"] is { } duration ? duration.GetValue<int>() * UsdPerVideoSecond : UsdPerPicture;
        });

    public Task<string> SubmitAsync(HiggsfieldRequest request, Guid key, CancellationToken cancellationToken = default)
        => Do(() =>
        {
            if (Submitted.FirstOrDefault(s => s.Key == key) is { } again)
            {
                return again.Id;
            }

            var id = $"hf-{++_lastId}";
            Submitted.Add(new FakeHiggsfieldRequest(id, request, key));
            return id;
        });

    public Task<HiggsfieldJob> StatusAsync(string requestId, CancellationToken cancellationToken = default)
        => Do(() => Jobs.GetValueOrDefault(requestId) ?? new HiggsfieldJob("in_progress", null, null));

    public Task DownloadAsync(string url, Stream destination, long maxBytes, CancellationToken cancellationToken = default)
    {
        byte[] file;
        lock (_lock)
        {
            if (Down)
            {
                throw new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, "Higgsfield can't be reached just now.");
            }

            if (!SocialGenerationRules.IsAllowedResult(url, ["higgsfield.ai"]))
            {
                throw new HiggsfieldRefusedException("Higgsfield gave the file somewhere Hourline doesn't download from.");
            }

            file = Files[url];
        }

        if (file.Length > maxBytes)
        {
            throw new HiggsfieldRefusedException("What Higgsfield made is larger than the library takes.");
        }

        return destination.WriteAsync(file, cancellationToken).AsTask();
    }

    public Task DeleteAsync(string requestId, CancellationToken cancellationToken = default)
        => Do(() =>
        {
            Deleted.Add(requestId);
            return true;
        });

    private Task<T> Do<T>(Func<T> answer)
    {
        lock (_lock)
        {
            if (Down)
            {
                throw new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, "Higgsfield can't be reached just now.");
            }

            if (Busy)
            {
                throw new HiggsfieldBusyException(TimeSpan.FromSeconds(30));
            }

            if (Refuses is { } reason)
            {
                throw new HiggsfieldRefusedException(reason);
            }

            return Task.FromResult(answer());
        }
    }
}
