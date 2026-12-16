using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Extensions;
using ID_Indetails.api.RateLimiting;
using ID_Indetails.api.Services.ContentStore.Implementation;
using ID_Indetails.api.Services.Demo.Abstraction;

namespace ID_Indetails.api.Middlewares;

/// <summary>
/// The demo server only (Program adds it with Demo:Enabled): nothing answers until the browser has entered the access code,
/// so a link that gets around can't sign in as a super admin and spend on Proton. Open without it: the health checks, what
/// the access page itself needs (the demo's status and the code's own endpoints, the company's name, logo and pictures), the
/// lead's public website, and downloads through the local file store's signed links (below).
/// </summary>
public sealed class DemoAccessMiddleware(RequestDelegate next)
{
    private static readonly string[] Open =
    [
        HostingServiceCollectionExtensions.HealthPath,
        HostingServiceCollectionExtensions.PublicHealthPath,
        "/api/demo",
        "/api/company/branding",
        "/api/company/logo",
        // the access page's own look, once branding has its pictures (company settings)
        "/api/company/sign-in-picture",
        "/api/company/background-mark",
        PublicWebsitePaths.Prefix,
    ];

    // the status and the code's own endpoints, but not the rest of /api/demo (reset, presentation)
    private static readonly string[] DemoOpen = ["/api/demo", "/api/demo/access", "/api/demo/access/check"];

    // A signed, expiring link of the local file store, for reading only: Higgsfield downloads the pictures it is sent
    // from here, and has no access code. The link itself is the permission (an HMAC over the file and its end), so
    // opening it gives away nothing a link doesn't already; uploads through the same path stay behind the code.
    private static bool IsSignedDownload(HttpRequest request) =>
        (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
        && request.Path.StartsWithSegments(LocalContentStore.ObjectLinkPrefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context, IDemoAccessService access)
    {
        var path = context.Request.Path;
        var open = path.StartsWithSegments("/api/demo")
            ? DemoOpen.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase))
            : Open.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
        if (open || IsSignedDownload(context.Request) || access.HasAccess(DemoAccessCookie.Read(context.Request)))
        {
            await next(context);
            return;
        }

        await ApiErrorWriter.WriteAsync(context, ErrorType.Authentication, ErrorCodes.DemoAccessRequired,
            "Enter the demo's access code first.", cancellationToken: context.RequestAborted);
    }
}
