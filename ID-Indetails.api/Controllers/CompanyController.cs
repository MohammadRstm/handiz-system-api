using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Request.Files;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Files.Abstraction;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ID_Indetails.api.Controllers;

/// <summary>Company settings and the company working week.</summary>
[ApiController]
[Route("api/company")]
public sealed class CompanyController(ICompanySettingsService settings, IWorkingTimeService workingTime) : ControllerBase
{
    /// <summary>Name, week start, time format and default currency; every page needs them.</summary>
    [HttpGet("settings")]
    [Authorize]
    public Task<CompanySettingsResponse> GetSettings(CancellationToken cancellationToken)
        => settings.GetAsync(cancellationToken);

    [HttpPut("settings")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> UpdateSettings(UpdateCompanySettingsRequest request, CancellationToken cancellationToken)
        => settings.UpdateAsync(request, cancellationToken);

    /// <summary>The company's own email address: the website shows it, and its contact form sends to it.</summary>
    [HttpPut("contact-email")]
    [HasAnyPermission(PermissionCodes.CompanySettingsManage, PermissionCodes.WebsiteManage)]
    public Task<CompanySettingsResponse> SetContactEmail(CompanyContactEmailRequest request, CancellationToken cancellationToken)
        => settings.SetContactEmailAsync(request, cancellationToken);

    /// <summary>Whether Proton may read project files: reading one sends its content to Anthropic, Proton's model provider.</summary>
    [HttpPut("proton-files")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> SetProtonFiles(CompanyProtonSwitchRequest request, CancellationToken cancellationToken)
        => settings.SetProtonFilesAsync(request, cancellationToken);

    /// <summary>Whether daily logs' voice notes are written out in words: each recording is then sent to OpenAI, the transcription provider.</summary>
    [HttpPut("voice-transcripts")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> SetVoiceTranscripts(CompanyProtonSwitchRequest request, CancellationToken cancellationToken)
        => settings.SetVoiceTranscriptsAsync(request, cancellationToken);

    /// <summary>Whether Proton suggests replies in the discussions with clients, for everyone (each person can also turn it off).</summary>
    [HttpPut("proton-suggestions")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> SetProtonSuggestions(CompanyProtonSwitchRequest request, CancellationToken cancellationToken)
        => settings.SetProtonSuggestionsAsync(request, cancellationToken);

    /// <summary>The logo, from the caller's upload.</summary>
    [HttpPut("logo")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> SetLogo(AttachFileRequest request, CancellationToken cancellationToken)
        => settings.SetLogoAsync(request, cancellationToken);

    [HttpDelete("logo")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> RemoveLogo(CancellationToken cancellationToken)
        => settings.RemoveLogoAsync(cancellationToken);

    /// <summary>The app's colours and Proton's orb (each lead's own look on a demo).</summary>
    [HttpPut("branding")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> UpdateBranding(CompanyBrandingRequest request, CancellationToken cancellationToken)
        => settings.SetBrandingAsync(request, cancellationToken);

    /// <summary>The picture beside the sign-in form, from the caller's upload.</summary>
    [HttpPut("sign-in-picture")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> SetSignInPicture(AttachFileRequest request, CancellationToken cancellationToken)
        => settings.SetSignInPictureAsync(request.FileId, cancellationToken);

    [HttpDelete("sign-in-picture")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> RemoveSignInPicture(CancellationToken cancellationToken)
        => settings.SetSignInPictureAsync(null, cancellationToken);

    /// <summary>The mark shown faintly behind the home page, from the caller's upload.</summary>
    [HttpPut("background-mark")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> SetBackgroundMark(AttachFileRequest request, CancellationToken cancellationToken)
        => settings.SetBackgroundMarkAsync(request.FileId, cancellationToken);

    [HttpDelete("background-mark")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public Task<CompanySettingsResponse> RemoveBackgroundMark(CancellationToken cancellationToken)
        => settings.SetBackgroundMarkAsync(null, cancellationToken);

    /// <summary>The company's name, logo and look, for the sign-in page. No sign-in needed.</summary>
    [HttpGet("branding")]
    [AllowAnonymous]
    public Task<BrandingResponse> Branding(CancellationToken cancellationToken) => settings.BrandingAsync(cancellationToken);

    /// <summary>The logo's image, for the sign-in page. No sign-in needed.</summary>
    [HttpGet("logo")]
    [AllowAnonymous]
    public async Task<IActionResult> Logo(CancellationToken cancellationToken)
        => Picture(await settings.OpenLogoAsync(cancellationToken));

    /// <summary>The sign-in picture's image, for the sign-in page. No sign-in needed.</summary>
    [HttpGet("sign-in-picture")]
    [AllowAnonymous]
    public async Task<IActionResult> SignInPicture(CancellationToken cancellationToken)
        => Picture(await settings.OpenSignInPictureAsync(cancellationToken));

    /// <summary>The background mark's image. No sign-in needed, like the logo.</summary>
    [HttpGet("background-mark")]
    [AllowAnonymous]
    public async Task<IActionResult> BackgroundMark(CancellationToken cancellationToken)
        => Picture(await settings.OpenBackgroundMarkAsync(cancellationToken));

    private FileStreamResult Picture(FileContent picture)
    {
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(picture.Content, picture.MimeType);
    }

    /// <summary>The policy in force today and every dated change.</summary>
    [HttpGet("working-time")]
    [Authorize]
    public Task<WorkingTimeResponse> GetWorkingTime(CancellationToken cancellationToken)
        => workingTime.GetAsync(cancellationToken);

    /// <summary>A new working week, break and overtime multiplier from today or a later date.</summary>
    [HttpPost("working-time")]
    [HasPermission(PermissionCodes.WorkingTimeManage)]
    public Task<WorkingTimeResponse> SetWorkingTime(SetWorkingTimeRequest request, CancellationToken cancellationToken)
        => workingTime.SetAsync(request, cancellationToken);
}
