using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Calls Higgsfield's API with the server's key, in the Authorization header only. Only the status and Higgsfield's own
/// error are logged, never the key. Made files are downloaded with a client of their own, which sends no key and
/// follows no redirect.
/// </summary>
public sealed class HiggsfieldClient(
    HttpClient http, IHttpClientFactory clients, IOptions<HiggsfieldOptions> options, ILogger<HiggsfieldClient> logger) : IHiggsfieldClient
{
    /// <summary>The client that downloads made files: no key, no redirects.</summary>
    public const string ResultsClient = "higgsfield-results";

    private const string Unavailable = "Higgsfield can't be reached just now. Try again in a few minutes.";

    private HiggsfieldOptions Settings => options.Value;

    public async Task<decimal> EstimateAsync(HiggsfieldRequest request, CancellationToken cancellationToken = default)
    {
        using var json = await SendAsync(HttpMethod.Post, $"estimate/{request.EndpointId}", request.Body.ToJsonString(), null, cancellationToken);
        return json.RootElement.TryGetProperty("usd", out var usd) && Number(usd) is { } value && value >= 0
            ? value
            : throw new HiggsfieldRefusedException("Higgsfield gave no price for this.");
    }

    public async Task<string> SubmitAsync(HiggsfieldRequest request, Guid key, CancellationToken cancellationToken = default)
    {
        using var json = await SendAsync(HttpMethod.Post, request.EndpointId, request.Body.ToJsonString(), key, cancellationToken);
        return Text(json.RootElement, "request_id") ?? throw new HiggsfieldRefusedException("Higgsfield's answer had no request id.");
    }

    public async Task<HiggsfieldJob> StatusAsync(string requestId, CancellationToken cancellationToken = default)
    {
        using var json = await SendAsync(HttpMethod.Get, $"requests/{Uri.EscapeDataString(requestId)}/status", null, null, cancellationToken);
        var root = json.RootElement;
        var output = root.TryGetProperty("video", out var video) ? Text(video, "url")
            : root.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array && images.GetArrayLength() > 0
                ? Text(images[0], "url")
                : null;
        var error = Text(root, "error") ?? (root.TryGetProperty("error", out var detail) && detail.ValueKind == JsonValueKind.Object ? Text(detail, "message") : null);
        return new HiggsfieldJob(Text(root, "status") ?? "failed", output, error);
    }

    public async Task DownloadAsync(string url, Stream destination, long maxBytes, CancellationToken cancellationToken = default)
    {
        if (!SocialGenerationRules.IsAllowedResult(url, Settings.ResultHosts))
        {
            logger.LogWarning("Higgsfield gave a file on a host that isn't allowed: {Host}.", Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "(not a link)");
            throw new HiggsfieldRefusedException("Higgsfield gave the file somewhere Hourline doesn't download from.");
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            using var response = await clients.CreateClient(ResultsClient).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Downloading a file Higgsfield made answered {Status}.", (int)response.StatusCode);
                throw new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, Unavailable);
            }

            if (response.Content.Headers.ContentLength > maxBytes)
            {
                throw new HiggsfieldRefusedException("What Higgsfield made is larger than the library takes.");
            }

            await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[81_920];
            long total = 0;
            int read;
            while ((read = await body.ReadAsync(buffer, limit.Token)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    throw new HiggsfieldRefusedException("What Higgsfield made is larger than the library takes.");
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), limit.Token);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("A file Higgsfield made couldn't be downloaded: {Reason}.", exception.GetType().Name);
            throw new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, Unavailable, exception);
        }
    }

    public async Task DeleteAsync(string requestId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var _ = await SendAsync(HttpMethod.Delete, $"requests/{Uri.EscapeDataString(requestId)}", null, null, cancellationToken);
        }
        catch (HiggsfieldRefusedException)
        {
            // gone already, or still running: it is deleted by Higgsfield when its days are up
        }
    }

    /// <summary>One call, held to the usual limit. 429 is "busy"; 5xx and a failed call are "unavailable"; anything else is a refusal.</summary>
    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? body, Guid? key, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(Settings.TimeoutSeconds));
        try
        {
            using var request = new HttpRequestMessage(method, $"{Settings.BaseUrl.TrimEnd('/')}/{path}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Key", $"{Settings.KeyId}:{Settings.KeySecret}");
            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }

            if (key is { } idempotency)
            {
                request.Headers.Add("Idempotency-Key", idempotency.ToString());
                request.Headers.Add("Hf-Expires-After", Settings.ExpiresAfterSeconds.ToString(CultureInfo.InvariantCulture));
            }

            using var response = await http.SendAsync(request, limit.Token);
            var text = await response.Content.ReadAsStringAsync(limit.Token);
            if (response.IsSuccessStatusCode)
            {
                return JsonDocument.Parse(text.Length == 0 ? "{}" : text);
            }

            var status = (int)response.StatusCode;
            var detail = Detail(text);
            logger.LogWarning("Higgsfield answered {Status}: {Detail}", status, detail);
            throw status switch
            {
                429 => new HiggsfieldBusyException(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1)),
                >= 500 => new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, Unavailable),
                (int)HttpStatusCode.Unauthorized => new ServiceUnavailableException(
                    ErrorCodes.SocialGenerationUnavailable, "Higgsfield didn't accept the server's key. Ask the developer to check it."),
                (int)HttpStatusCode.Forbidden => new HiggsfieldRefusedException("Higgsfield's balance is empty. Add funds in its Console."),
                _ => new HiggsfieldRefusedException($"Higgsfield refused it: {detail}"),
            };
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Higgsfield couldn't be reached or gave an answer that isn't JSON: {Reason}.", exception.GetType().Name);
            throw new ServiceUnavailableException(ErrorCodes.SocialGenerationUnavailable, Unavailable, exception);
        }
    }

    /// <summary>Higgsfield's own words about a refusal, cut short.</summary>
    private static string Detail(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            var detail = Text(json.RootElement, "detail") ?? Text(json.RootElement, "message") ?? "no reason given";
            return SocialGenerationRules.Trim(detail, 200);
        }
        catch (JsonException)
        {
            return "no reason given";
        }
    }

    private static decimal? Number(JsonElement value)
        => value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
