using System.Globalization;
using System.Text;

namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// Which of the things Proton keeps track of bear on a question (decided 25 December 2026, when unasked reminders turned
/// up in most answers): those whose project, client or person the question names. Told apart here, not by the model,
/// which brought up whatever its context listed however plainly it was asked not to.
/// </summary>
public static class ProtonFollowUpFit
{
    /// <summary>A word this short tells no name apart, unless it is written in capitals (ZS, MUV).</summary>
    private const int ShortestWord = 3;

    /// <summary>What a name shares with many others, so it says nothing of which one is meant.</summary>
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "of", "de", "la", "le", "el", "al", "new", "our", "project", "projects", "client", "clients", "company", "group", "family",
        "house", "home", "villa", "villas", "apartment", "apartments", "residence", "residences", "building", "tower", "towers", "park", "hotel",
        "office", "offices", "studio", "restaurant", "cafe", "shop", "store", "school", "clinic", "hospital", "center", "centre", "mall", "design",
        "interior", "interiors", "phase", "site", "block", "table", "street", "road", "first", "second", "mr", "mrs", "ms", "dr",
        // in capitals in anyone's note, and in questions about anything
        "execution", "website", "social", "media", "talent", "boq", "boqs", "vo", "vos", "pdf", "usd", "lbp", "tva", "vat", "proton",
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
    };

    /// <summary>
    /// Whether <paramref name="question"/> names the record: its whole name, or the word people call it by, which is the
    /// first one it doesn't share with many others ("Gem" for Gem Lake Park, "Mounir" for Villa Mounir).
    /// </summary>
    public static bool Names(string question, string name)
    {
        var asked = Words(question);
        var words = Words(name);
        return words.Count > 0 && (Runs(asked, words) || (words.FirstOrDefault(Tells) is { } called && asked.Contains(called, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>Whether <paramref name="question"/> names this person: by either of their names.</summary>
    public static bool NamesPerson(string question, string name)
    {
        var asked = Words(question);
        return Words(name).Any(w => Tells(w) && asked.Contains(w, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether <paramref name="question"/> names something <paramref name="note"/> names in its own words, such as a
    /// client's company: words in capitals side by side are taken for one name. Its first word is capital anyway.
    /// </summary>
    public static bool NamesSomethingIn(string question, string note)
    {
        var words = Words(note);
        var name = new List<string>();
        for (var i = 1; i <= words.Count; i++)
        {
            if (i < words.Count && char.IsUpper(words[i][0]))
            {
                name.Add(words[i]);
                continue;
            }

            if (name.Exists(Tells) && Names(question, string.Join(' ', name)))
            {
                return true;
            }

            name.Clear();
        }

        return false;
    }

    private static bool Tells(string word)
        => !Common.Contains(word) && (word.Length >= ShortestWord || (word.Length == ShortestWord - 1 && word.All(char.IsUpper)));

    /// <summary>Whether the words of <paramref name="name"/> stand in <paramref name="asked"/> one after another.</summary>
    private static bool Runs(IReadOnlyList<string> asked, IReadOnlyList<string> name)
        => Enumerable.Range(0, Math.Max(0, asked.Count - name.Count + 1))
            .Any(start => name.Select((word, i) => string.Equals(word, asked[start + i], StringComparison.OrdinalIgnoreCase)).All(same => same));

    /// <summary>The words of a text, without what is only written on them: "Mounir's" is Mounir, and é is e.</summary>
    private static List<string> Words(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(letter))
            {
                word.Append(letter);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark && word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }

        if (word.Length > 0)
        {
            words.Add(word.ToString());
        }

        return words;
    }
}
