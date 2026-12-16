using System.Buffers.Text;
using System.Security.Cryptography;
using ID_Indetails.api.Proton.Safety;
using ID_Indetails.api.Services.Email.Abstraction;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Geocoding.Abstraction;
using ID_Indetails.api.Services.GoogleAnalytics.Abstraction;
using ID_Indetails.api.Services.Push.Abstraction;
using ID_Indetails.api.Services.Realtime.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.IntegrationTests.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Hosts the real API in memory against its own throwaway MySQL database, with email
/// captured instead of sent. Everything else (auth, validation, error handling, rate
/// limiting, repositories) is the production code.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SetupKey = "integration-test-setup-key";

    public const string SigningKey = "integration-tests-signing-key-that-is-long-enough-0123456789";

    private readonly MigratedDatabaseFixture _database = new();

    public CapturingEmailSender Emails { get; } = new();

    /// <summary>The map service the website's places are looked up with: a few known places, never the internet.</summary>
    public FakeGeocoder Geocoder { get; } = new();

    /// <summary>Google Analytics, answered by the tests: the website's analytics never reach Google.</summary>
    public FakeGoogleAnalytics Analytics { get; } = new();

    /// <summary>Meta, answered by the tests: social media's connection never reaches Facebook or Instagram.</summary>
    public FakeMeta Meta { get; } = new();

    /// <summary>Higgsfield, answered by the tests: making media never reaches it, and never spends anything.</summary>
    public FakeHiggsfield Higgsfield { get; } = new();

    /// <summary>The transcription provider: voice notes are never sent to OpenAI.</summary>
    public FakeVoiceTranscriber Transcriber { get; } = new();

    public CapturingLivePublisher Live { get; } = new();

    /// <summary>Pushes are never sent to Expo or a browser's push service from tests; they land here when <see cref="PushEnabled"/>.</summary>
    public CapturingPushProvider Push { get; } = new();

    /// <summary>A VAPID key pair made for this test run, so browsers can register when pushes are on.</summary>
    private static readonly (string Public, string Private) Vapid = NewVapidKeys();

    /// <summary>Uploads of this API, deleted with it.</summary>
    public string FilesRoot { get; } = Path.Combine(Path.GetTempPath(), $"idi_test_files_{Guid.NewGuid():N}");

    /// <summary>The client portal's content of this API (the local content store), deleted with it.</summary>
    public string ContentStoreRoot { get; } = Path.Combine(Path.GetTempPath(), $"idi_test_content_{Guid.NewGuid():N}");

    public MigratedDatabaseFixture Database => _database;

    /// <summary>Per-IP auth requests per minute. High by default so tests don't trip it.</summary>
    protected virtual int AuthPermitsPerMinute => 10_000;

    /// <summary>Per signed-in user requests per minute. High by default so tests don't trip it.</summary>
    protected virtual int UserPermitsPerMinute => 100_000;

    /// <summary>Off by default, so the other tests don't queue pushes.</summary>
    protected virtual bool PushEnabled => false;

    /// <summary>None by default, so a contact form with no company address set answers 503.</summary>
    protected virtual string ContactFallbackAddress => string.Empty;

    public Task InitializeAsync() => _database.InitializeAsync();

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
        if (Directory.Exists(FilesRoot))
        {
            Directory.Delete(FilesRoot, recursive: true);
        }

        if (Directory.Exists(ContentStoreRoot))
        {
            Directory.Delete(ContentStoreRoot, recursive: true);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _database.ConnectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("Setup:SuperAdminKey", SetupKey);
        builder.UseSetting("RateLimiting:AuthPermitsPerMinute", AuthPermitsPerMinute.ToString());
        builder.UseSetting("RateLimiting:SetupPermitsPerHour", "10000");
        builder.UseSetting("RateLimiting:UserPermitsPerMinute", UserPermitsPerMinute.ToString());
        builder.UseSetting("RateLimiting:AnonymousPermitsPerMinute", "100000");
        // the website's contact form is limited by address, and every test here comes from the same one
        builder.UseSetting("RateLimiting:WebsiteContactPermitsPerHour", "1000");
        builder.UseSetting("RateLimiting:CareersApplicationPermitsPerHour", "1000");

        // Tests run the scheduled checks themselves, once their data is ready.
        builder.UseSetting("NotificationScheduler:Enabled", "false");
        builder.UseSetting("NotificationScheduler:CleanupEnabled", "false");
        builder.UseSetting("ExchangeRateFeed:Enabled", "false");
        builder.UseSetting("Proton:History:CleanupEnabled", "false");
        // the tests run the minute's check themselves, on their own rows
        builder.UseSetting("Proton:FollowUps:JobEnabled", "false");
        builder.UseSetting("FileStorage:RootPath", FilesRoot);
        builder.UseSetting("FileStorage:CleanupEnabled", "false");
        builder.UseSetting("ContentStore:Provider", "Local");
        builder.UseSetting("ContentStore:Local:RootPath", ContentStoreRoot);
        builder.UseSetting("PortalContent:JobsEnabled", "false");
        builder.UseSetting("Social:Media:WorkerEnabled", "false");
        builder.UseSetting("Social:Higgsfield:WorkerEnabled", "false");
        // voice notes are written out only when a test runs the runner itself (ProtonWorkTests), and only to
        // FakeVoiceTranscriber: the key just lets the runner send (voice chat stays off without Proton:Voice:Enabled)
        builder.UseSetting("Proton:Voice:TranscriptWorkerEnabled", "false");
        builder.UseSetting("Proton:Voice:ApiKey", "voice-test-key");
        // "Plan with Proton" runs stay queued unless a test turns the worker on (SocialPlanRunsTests)
        builder.UseSetting("Proton:SocialPlanning:WorkerEnabled", "false");
        builder.UseSetting("Social:Media:CleanupEnabled", "false");
        builder.UseSetting("Social:Publishing:Enabled", "false");
        builder.UseSetting("Social:Publishing:ConnectionCheckEnabled", "false");
        builder.UseSetting("Social:Analytics:Enabled", "false");
        builder.UseSetting("LeadSearch:Enabled", "false");
        builder.UseSetting("Push:DeviceCleanupEnabled", "false");
        builder.UseSetting("Push:Enabled", PushEnabled ? "true" : "false");
        builder.UseSetting("Push:WebPush:PublicKey", Vapid.Public);
        builder.UseSetting("Push:WebPush:PrivateKey", Vapid.Private);
        builder.UseSetting("WebsiteContact:FallbackAddress", ContactFallbackAddress);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<IGeocoder>();
            services.AddSingleton<IGeocoder>(Geocoder);
            services.RemoveAll<IGoogleAnalyticsClient>();
            services.AddSingleton<IGoogleAnalyticsClient>(Analytics);
            services.RemoveAll<IMetaClient>();
            services.AddSingleton<IMetaClient>(Meta);
            services.RemoveAll<IHiggsfieldClient>();
            services.AddSingleton<IHiggsfieldClient>(Higgsfield);
            services.RemoveAll<IVoiceTranscriber>();
            services.AddSingleton<IVoiceTranscriber>(Transcriber);
            services.RemoveAll<IPlaceDirectory>();
            services.AddSingleton<IPlaceDirectory>(TestPlaces.Directory());
            services.RemoveAll<ILivePublisher>();
            services.AddSingleton<ILivePublisher>(Live);
            services.RemoveAll<IPushProvider>();
            services.AddSingleton<IPushProvider>(Push);
            // the email sender was replaced above: wrap it again, as the API wraps the real one
            services.AddProtonSideEffectGuards();
        });
    }

    private static (string Public, string Private) NewVapidKeys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(includePrivateParameters: true);
        return (Base64Url.EncodeToString([4, .. parameters.Q.X!, .. parameters.Q.Y!]), Base64Url.EncodeToString(parameters.D));
    }

    /// <summary>An HTTPS client (the refresh cookie is Secure) that does not manage cookies itself.</summary>
    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false,
    });
}

/// <summary>Same API with a tight auth rate limit, to prove the limit is enforced.</summary>
public sealed class RateLimitedApiFactory : ApiFactory
{
    protected override int AuthPermitsPerMinute => 3;
}

/// <summary>Same API with pushes on, sent to <see cref="ApiFactory.Push"/>.</summary>
public sealed class PushApiFactory : ApiFactory
{
    protected override bool PushEnabled => true;
}

/// <summary>Same API with a tight per-user limit, to prove every signed-in endpoint is limited.</summary>
public sealed class UserRateLimitedApiFactory : ApiFactory
{
    protected override int UserPermitsPerMinute => 5;
}
