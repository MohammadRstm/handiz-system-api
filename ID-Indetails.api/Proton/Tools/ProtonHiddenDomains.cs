using ID_Indetails.api.Proton.Memory;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>
/// What Proton is told about the businesses this app doesn't show (<c>Proton:HiddenDomains</c>): with each question, so
/// it says so at once, and when a tool would have opened something of theirs.
/// </summary>
public static class ProtonHiddenDomains
{
    /// <summary>The line in a question's context; null when every business is shown.</summary>
    public static string? Note(IReadOnlyList<string> hidden)
    {
        if (hidden.Count == 0)
        {
            return null;
        }

        var names = string.Join(" and ", hidden.Select(ProtonCompanyFactsService.AreaName));
        return $"Not available here: {names}. This app has no page, record or form of it. Asked for anything of it, say it "
            + "isn't available here, by its name, and don't look it up, open it, change it or offer it. Never bring it up "
            + "yourself. Company-wide totals may still count it: say so only where it explains a figure.";
    }

    /// <summary>What the model gets instead of an opening.</summary>
    public static string Refusal(string domain)
    {
        var name = ProtonCompanyFactsService.AreaName(domain);
        return $"{name} isn't available here, so nothing was opened. Tell the user {name} isn't available here, and don't try another way to open it.";
    }
}
