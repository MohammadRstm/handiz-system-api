using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Extensions;
using ID_Indetails.api.Hubs;
using ID_Indetails.api.Middlewares;
using ID_Indetails.api.Proton.Ui;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddApi(builder.Configuration);
builder.Services.AddAuth(builder.Configuration);
// Before the application services: they end by wrapping the content store with Proton's guards.
builder.Services.AddContentStore(builder.Configuration, builder.Environment);
builder.Services.AddApplicationServices();
// Signing in as any account without its password, for the sign-in page's account picker: Development and the demo server
// only (behind its access code). Anywhere else its controller isn't part of the app and its services aren't registered.
builder.Services.AddDevSignIn(builder.Environment.IsDevelopment() || builder.Configuration.DemoEnabled());
// The public demo server's switch (docs/demo.md): off unless Demo:Enabled is set, which only the demo server's .env does.
builder.Services.AddDemo(builder.Configuration);
builder.Services.AddHosting(builder.Configuration, builder.Environment);
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
// Proton's spots table rides on its ProtonSpot schema, for the app's tests (Proton/Ui/ProtonSpotsSchemaTransformer.cs).
builder.Services.AddOpenApi(options => options.AddSchemaTransformer<ProtonSpotsSchemaTransformer>());

var app = builder.Build();

// Configure the HTTP request pipeline.
// First, so everything after sees the visitor's address and scheme, not the proxy's (production only).
if (HostingServiceCollectionExtensions.BehindProxy(app.Configuration))
{
    app.UseForwardedHeaders();
}

// Who the request is from, on every line it logs; first, so the error handler's lines have it too.
app.UseMiddleware<RequestLogScopeMiddleware>();
// Then its cost, timing the whole request: failed and slow ones always, every one in development.
app.UseMiddleware<RequestCostMiddleware>();

// Before everything that answers, error pages included.
app.UseMiddleware<ApiResponseHeadersMiddleware>();

app.UseExceptionHandler();

// The demo server only: nothing answers until the browser has entered the access code (docs/demo.md).
if (app.Configuration.DemoEnabled())
{
    app.UseMiddleware<DemoAccessMiddleware>();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();

app.UseCors(ClientCorsOptions.PolicyName);

app.UseAuthentication();

// After authentication so the global limit can count per signed-in user.
app.UseRateLimiter();

app.UseAuthorization();

app.UseMiddleware<LastSeenMiddleware>();

// Sends a successful request's live signals once its changes are committed.
app.UseMiddleware<LiveUpdatesMiddleware>();

app.MapControllers();
// For the container platform, on the private network: nginx doesn't serve it publicly.
app.MapHealthChecks(HostingServiceCollectionExtensions.HealthPath).AllowAnonymous().DisableRateLimiting();
app.MapHealthChecks(HostingServiceCollectionExtensions.PublicHealthPath).AllowAnonymous();
app.MapHub<LiveHub>(LiveHub.Path, options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<PortalHub>(PortalHub.Path, options => options.CloseOnAuthenticationExpiration = true);

app.Run();

/// <summary>Exposed so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
