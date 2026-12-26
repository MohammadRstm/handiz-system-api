using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Services.Execution.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Execution.Implementation;

/// <summary>
/// OpenAI's transcription (<c>POST {BaseUrl}audio/transcriptions</c>), with the key Proton's voice conversations use. Only
/// the recording is sent: no name, no site, no person. A refused recording is given up on; a busy or unreachable
/// provider, or a key it doesn't accept, is tried again later.
/// </summary>
public sealed class OpenAiVoiceTranscriber(IHttpClientFactory clients, IOptions<ProtonOptions> options, ILogger<OpenAiVoiceTranscriber> logger)
    : IVoiceTranscriber
{
    public const string ClientName = "voice-transcripts";

    private ProtonVoiceOptions Voice => options.Value.Voice;

    public async Task<VoiceWords> TranscribeAsync(VoiceRecording recording, CancellationToken cancellationToken)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(recording.Data);
        file.Headers.ContentType = MediaTypeHeaderValue.TryParse(recording.MimeType, out var type) ? type : new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", "voice-note" + Extension(recording));
        content.Add(new StringContent(Voice.TranscriptionModel), "model");
        content.Add(new StringContent("json"), "response_format");

        var baseUrl = Voice.BaseUrl.EndsWith('/') ? Voice.BaseUrl : Voice.BaseUrl + "/";
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(baseUrl), "audio/transcriptions")) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Voice.ApiKey);

        HttpResponseMessage response;
        try
        {
            response = await clients.CreateClient(ClientName).SendAsync(request, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Voice transcripts: the provider couldn't be reached ({Error}).", exception.GetType().Name);
            throw new VoiceTranscriptionException(false, "The transcription provider couldn't be reached.");
        }

        using var _ = response;
        if (!response.IsSuccessStatusCode)
        {
            // the status only: the provider's message may echo the request
            var refused = response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge
                or HttpStatusCode.UnsupportedMediaType or HttpStatusCode.UnprocessableEntity;
            logger.LogWarning("Voice transcripts: the provider answered HTTP {Status}.", (int)response.StatusCode);
            throw new VoiceTranscriptionException(refused, refused ? "The provider refused the recording." : "The provider couldn't write it out now.");
        }

        try
        {
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var words = json.RootElement.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
            return new VoiceWords(words ?? string.Empty, SecondsOf(json.RootElement) ?? SecondsAtRecordersRate(recording.Data.Length));
        }
        catch (JsonException)
        {
            logger.LogWarning("Voice transcripts: the provider's answer wasn't JSON.");
            throw new VoiceTranscriptionException(false, "The provider's answer couldn't be read.");
        }
    }

    /// <summary>The time the provider counted (<c>usage: {type: "duration", seconds}</c>); null from a model that counts tokens instead.</summary>
    private static int? SecondsOf(JsonElement answer)
        => answer.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object
            && usage.TryGetProperty("seconds", out var seconds) && seconds.ValueKind == JsonValueKind.Number
            ? (int)Math.Ceiling(seconds.GetDouble())
            : null;

    /// <summary>An estimate when the provider gives no time: the app records speech at 32 kbit/s, which is 4,000 bytes a second.</summary>
    private static int SecondsAtRecordersRate(int bytes) => (int)Math.Ceiling(bytes / 4_000d);

    /// <summary>The provider tells the format from the name's extension.</summary>
    private static string Extension(VoiceRecording recording) => recording.MimeType.ToLowerInvariant() switch
    {
        var t when t.StartsWith("audio/webm", StringComparison.Ordinal) => ".webm",
        var t when t.StartsWith("audio/ogg", StringComparison.Ordinal) => ".ogg",
        var t when t.StartsWith("audio/mp4", StringComparison.Ordinal) || t.StartsWith("audio/x-m4a", StringComparison.Ordinal) => ".m4a",
        var t when t.StartsWith("audio/mpeg", StringComparison.Ordinal) => ".mp3",
        var t when t.StartsWith("audio/wav", StringComparison.Ordinal) || t.StartsWith("audio/x-wav", StringComparison.Ordinal) => ".wav",
        _ => Path.GetExtension(recording.FileName) is { Length: > 1 } extension ? extension : ".webm",
    };
}
