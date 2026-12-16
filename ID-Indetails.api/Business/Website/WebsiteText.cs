using System.Text;
using System.Text.RegularExpressions;

namespace ID_Indetails.api.Business.Website;

/// <summary>
/// The website's texts as one plain line or as HTML. Descriptions are typed in the Website area as plain text: a blank line
/// starts a paragraph, and **two stars** on each side stress words.
/// </summary>
public static partial class WebsiteText
{
    /// <summary>
    /// The five characters that could start markup or end a quoted attribute, as entities; every other character, of any
    /// script, stays as typed. Safe in text and in double-quoted attributes, which is everywhere the pages put text.
    /// </summary>
    public static string Encode(string text)
        => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    /// <summary>One line without the stars: for titles, descriptions and structured data.</summary>
    public static string Plain(string text) => Spaces().Replace(text.Replace("**", string.Empty), " ").Trim();

    /// <summary>The start of the plain text, cut after a word to at most <paramref name="max"/> characters, ending in "…" when cut.</summary>
    public static string Summary(string text, int max = 160)
    {
        var plain = Plain(text);
        if (plain.Length <= max)
        {
            return plain;
        }

        var cut = plain[..(max - 1)];
        var space = cut.LastIndexOf(' ');
        return $"{(space > max / 2 ? cut[..space] : cut).TrimEnd(' ', ',', ';', ':', '.', '-')}…";
    }

    /// <summary>Paragraphs as HTML: a blank line starts a new one, a single line break stays one, and **words** are strong.</summary>
    /// <param name="stress">False for text typed elsewhere than the Website area (a job's), where stars are just stars.</param>
    public static string Paragraphs(string text, bool stress = true)
    {
        var html = new StringBuilder();
        foreach (var paragraph in BlankLines().Split(text.Trim()).Where(p => p.Trim().Length > 0))
        {
            var lines = paragraph.Trim().Split('\n')
                .Select(line => Encode(line.Trim()))
                .Select(line => stress ? Stars().Replace(line, "<strong>$1</strong>") : line);
            html.Append("<p>").AppendJoin("<br>", lines).Append("</p>");
        }

        return html.ToString();
    }

    /// <summary>"Beirut", "Beirut and Abidjan", "Beirut, Tyre and Abidjan".</summary>
    public static string List(IReadOnlyList<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}",
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\r?\n[ \t]*\r?\n\s*")]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Stars();
}
