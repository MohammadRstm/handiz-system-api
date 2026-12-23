using ID_Indetails.api.Services.Common.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>Small formatting rules shared by the tools, so every tool reads the same to the model.</summary>
public static class ProtonText
{
    /// <summary>Text people wrote, cut to <paramref name="max"/> characters so one long note can't flood the answer.</summary>
    public static string? Cut(string? text, int max)
        => text is null || text.Length <= max ? text : text[..max] + "…";

    /// <summary>
    /// Words as they compare when quoted back: lower case, letters and digits only, one space between them. So a quote
    /// of what the user said still matches when its punctuation or spacing was tidied on the way.
    /// </summary>
    public static string Loose(string? text)
        => string.Join(' ', new string((text ?? string.Empty).Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static readonly HashSet<string> YesWords = new(StringComparer.Ordinal)
    {
        // English
        "yes", "yeah", "yep", "yup", "sure", "ok", "okay", "okey", "confirm", "confirmed", "approve", "approved", "proceed",
        "correct", "agreed", "absolutely", "definitely", "affirmative", "alright",
        // French
        "oui", "ouais", "confirme", "confirmez", "valide", "validez", "parfait", "daccord",
        // Arabic, in Latin letters and its own
        "yalla", "tamam", "mashi", "meshe", "akid", "aywa", "aiwa", "na3am", "naam", "mwafa2", "eh",
        "نعم", "اكيد", "أكيد", "تمام", "ماشي", "يلا", "ايوا", "أيوا", "ايه", "إيه", "اي", "أي", "موافق", "اوكي", "أوكي", "اوك", "أكد", "اكد", "طيب", "صح",
    };

    private static readonly string[] YesPhrases =
    [
        "go ahead", "do it", "go for it", "sounds good", "looks good", "send it", "make it", "that s right", "thats right", "carry on",
        "vas y", "allez y", "d accord", "c est bon", "fais le",
    ];

    /// <summary>
    /// Whether words hold a plain yes, in the languages the company speaks. A floor under the model's own reading of
    /// the answer for a strong card, never the reading itself: "thanks" or a question can't pass for agreeing to it.
    /// </summary>
    public static bool SaysYes(string? text)
    {
        var words = Loose(text);
        return words.Split(' ').Any(YesWords.Contains) || YesPhrases.Any(p => $" {words} ".Contains($" {p} ", StringComparison.Ordinal));
    }

    private static readonly HashSet<string> StayWords = new(StringComparer.Ordinal)
    {
        // English
        "stay", "here", "keep", "remain",
        // French
        "reste", "rester", "restez", "ici",
        // Arabic, in Latin letters and its own
        "khallini", "khalline", "khallina", "hon", "hone", "hown",
        "خليني", "خلينا", "ابقى", "ابقي", "هون", "هنا", "هنيك",
    };

    private static readonly string[] StayPhrases =
    [
        "don t open", "dont open", "do not open", "don t take me", "dont take me", "do not take me", "don t move", "dont move",
        "n ouvre pas", "ne m emmene pas",
    ];

    /// <summary>
    /// Whether words ask to stay where the user is, in the languages the company speaks: a floor under the model's
    /// reading, so "do it now" quoted from the request can't pass for it.
    /// </summary>
    public static bool AsksToStay(string? text)
    {
        var words = Loose(text);
        return words.Split(' ').Any(StayWords.Contains) || StayPhrases.Any(p => $" {words} ".Contains($" {p} ", StringComparison.Ordinal));
    }

    public static decimal Hours(int minutes) => Math.Round(minutes / 60m, 1);

    public static decimal Hours(decimal hours) => Math.Round(hours, 1);

    /// <summary>An instant as the company's local date and time, which is how people talk about it.</summary>
    public static string Local(this IClock clock, DateTime utc) => clock.ToCompanyTime(utc).ToString("yyyy-MM-dd HH:mm");

    public static string? Local(this IClock clock, DateTime? utc) => utc is { } value ? clock.Local(value) : null;

    public static int Limit(int? requested, int fallback, int max) => Math.Clamp(requested ?? fallback, 1, max);
}

/// <summary>The two domains, as tool inputs: the model can only name one that exists.</summary>
public enum ProtonDomain
{
    Design,
    Execution,
}

public static class ProtonDomainCodes
{
    public static string Code(this ProtonDomain domain) => domain == ProtonDomain.Design ? Constants.DomainCodes.Design : Constants.DomainCodes.Execution;

    public static string? Code(this ProtonDomain? domain) => domain?.Code();
}
