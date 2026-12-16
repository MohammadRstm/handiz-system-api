using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// Company-wide settings. This is a single-company system, so the table holds exactly one
/// row: a CHECK constraint pins <see cref="Id"/> to 1.
/// </summary>
public class CompanySettings
{
    public const byte SingletonId = 1;

    public byte Id { get; set; } = SingletonId;

    public string Name { get; set; } = string.Empty;

    /// <summary>Printed on the letterhead of invoices, quotes and BOQs.</summary>
    public string? Address { get; set; }

    /// <summary>Printed on the letterhead of invoices, quotes and BOQs, e.g. indetails.com.</summary>
    public string? Website { get; set; }

    public long? LogoFileId { get; set; }

    // The look of the app (docs/company.md, "Branding"): each lead's own, in its data, so a demo carries it.
    // The defaults are the app's own look.

    /// <summary>The colours the whole app is drawn in.</summary>
    public BrandTheme BrandTheme { get; set; } = BrandTheme.Default;

    /// <summary>How Proton's orb is coloured.</summary>
    public OrbStyle OrbStyle { get; set; } = OrbStyle.Colour;

    /// <summary>A picture beside the sign-in form; none keeps the plain sign-in page.</summary>
    public long? SignInPictureFileId { get; set; }

    /// <summary>A mark shown faintly behind the home page; none keeps the company's own mark.</summary>
    public long? BackgroundMarkFileId { get; set; }

    /// <summary>
    /// The company's own address: the website shows it, and its contact form sends here. Edited in Company settings or
    /// on the Website page.
    /// </summary>
    public string? ContactEmail { get; set; }

    /// <summary>The website's favicon.</summary>
    public long? WebsiteFaviconFileId { get; set; }

    /// <summary>
    /// When the website was put under construction (it then shows only its construction page, Contact and Privacy);
    /// null while it is live. Switched on the Website area's Site page.
    /// </summary>
    public DateTime? WebsiteUnderConstructionSince { get; set; }

    /// <summary>IANA zone used for overtime, day boundaries and "today" (e.g. Asia/Beirut).</summary>
    public string TimeZone { get; set; } = "Asia/Beirut";

    /// <summary>0 = Sunday, 1 = Monday.</summary>
    public byte WeekStart { get; set; } = 1;

    public bool Use24HourTime { get; set; }

    public string DefaultCurrency { get; set; } = "USD";

    /// <summary>
    /// Whether Proton may read project files (read_project_file): reading one sends its content to Anthropic, Proton's
    /// model provider. Off until someone with company_settings:manage turns it on in Company settings.
    /// </summary>
    public bool ProtonReadsFiles { get; set; }

    /// <summary>
    /// Whether Proton suggests replies in the discussions with clients, for everyone. On by default; each person can
    /// also turn it off for themselves (<see cref="User.ProtonReplySuggestions"/>).
    /// </summary>
    public bool ProtonReplySuggestions { get; set; } = true;

    /// <summary>
    /// Whether daily logs' voice notes are written out in words: each recording is sent to OpenAI, the transcription
    /// provider. Off until someone with company_settings:manage turns it on in Company settings.
    /// </summary>
    public bool VoiceTranscripts { get; set; }

    // The working week, break and overtime multiplier are dated: see WorkingTimePolicy.

    public DateTime? UpdatedAt { get; set; }

    public long? UpdatedById { get; set; }
}
