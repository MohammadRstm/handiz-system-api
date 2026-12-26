using System.Net;
using System.Text;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Execution.Implementation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ID_Indetails.UnitTests.Services;

public class VoiceTranscriberTests
{
    private static readonly VoiceRecording Recording = new([1, 2, 3], "audio/webm;codecs=opus", "Rami at the Mila site.webm");

    /// <summary>Answers with one reply, or throws as if unreachable, and keeps the request.</summary>
    private sealed class Provider(HttpStatusCode status, string body, bool unreachable = false) : HttpMessageHandler
    {
        public HttpRequestMessage? Asked { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (unreachable) throw new HttpRequestException("No route to host.");
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static OpenAiVoiceTranscriber Transcriber(Provider provider) => new(
        new Clients(provider),
        Options.Create(new ProtonOptions { Voice = new ProtonVoiceOptions { ApiKey = "voice-key", BaseUrl = "https://voice.test/v1" } }),
        NullLogger<OpenAiVoiceTranscriber>.Instance);

    [Fact]
    public async Task A_recording_is_sent_alone_with_the_model_and_comes_back_as_words()
    {
        var provider = new Provider(HttpStatusCode.OK, "{\"text\":\"The slab was poured.\",\"usage\":{\"type\":\"duration\",\"seconds\":6}}");

        (await Transcriber(provider).TranscribeAsync(Recording, CancellationToken.None)).ShouldBe(new VoiceWords("The slab was poured.", 6));

        provider.Asked!.RequestUri!.ToString().ShouldBe("https://voice.test/v1/audio/transcriptions");
        provider.Asked.Headers.Authorization!.Scheme.ShouldBe("Bearer");
        var body = provider.Body.ShouldNotBeNull();
        body.ShouldContain("gpt-transcribe");
        // the file goes under a name of its own, never the person's file name
        body.ShouldContain("voice-note.webm");
        body.ShouldNotContain("Rami");
    }

    [Theory]
    [InlineData("{\"text\":\"Hello.\"}")]
    [InlineData("{\"text\":\"Hello.\",\"usage\":{\"type\":\"tokens\",\"input_tokens\":14}}")]
    public async Task Without_a_time_from_the_provider_it_is_estimated_from_the_recorders_rate(string answer)
    {
        // 9,000 bytes at 4,000 a second
        var recording = Recording with { Data = new byte[9_000] };

        (await Transcriber(new Provider(HttpStatusCode.OK, answer)).TranscribeAsync(recording, CancellationToken.None)).ShouldBe(new VoiceWords("Hello.", 3));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, true)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, true)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    public async Task A_refused_recording_is_given_up_on_and_a_busy_provider_is_tried_later(HttpStatusCode status, bool permanent)
    {
        var failure = await Should.ThrowAsync<VoiceTranscriptionException>(
            () => Transcriber(new Provider(status, "{}")).TranscribeAsync(Recording, CancellationToken.None));

        failure.Permanent.ShouldBe(permanent);
    }

    [Fact]
    public async Task An_unreachable_provider_is_tried_later()
    {
        var failure = await Should.ThrowAsync<VoiceTranscriptionException>(
            () => Transcriber(new Provider(HttpStatusCode.OK, "{}", unreachable: true)).TranscribeAsync(Recording, CancellationToken.None));

        failure.Permanent.ShouldBeFalse();
    }
}
