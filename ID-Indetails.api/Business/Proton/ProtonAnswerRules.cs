using System.Text.RegularExpressions;

namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// The user sees only the text of an answer, never the model's reasoning. A model that drafted its answer while
/// reasoning sometimes writes "the answer is above": these rules drop such a pointer when nothing is above it.
/// </summary>
public static partial class ProtonAnswerRules
{
    /// <summary>
    /// The words of one reply, from its blocks in order; null stands for a block that isn't text (a search, a lookup, its
    /// reasoning). Words quoted from web pages come as many blocks that are one sentence, so blocks side by side are
    /// joined as they are; only what the model did in between starts a new paragraph.
    /// </summary>
    public static string Written(IEnumerable<string?> blocks)
    {
        var written = "";
        var apart = false;
        foreach (var block in blocks)
        {
            if (block is null)
            {
                apart = true;
            }
            else if (!string.IsNullOrWhiteSpace(block) || !apart)
            {
                written = apart && written.Length > 0 ? $"{written.TrimEnd()}\n\n{block.TrimStart()}" : written + block;
                apart = false;
            }
        }

        return written.Trim();
    }

    /// <summary>A short opening sentence that points at an answer "above".</summary>
    [GeneratedRegex(@"^\s*(?:I've|I have|The|My|Your|That|It)\b[^.!?\n]{0,80}\babove\b[^.!?\n]{0,40}[.!?]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Pointer();

    /// <summary>
    /// The answer to show, from what was written alongside the buttons (<paramref name="before"/>) and what closed the
    /// turn (<paramref name="last"/>). A line before the buttons that only points "above" is dropped when the real
    /// answer came after it, and an answer never opens by pointing at something above it.
    /// </summary>
    public static string Join(string before, string last)
    {
        if (last.Length > 0 && before.Length > 0 && PointsAbove(before))
        {
            before = "";
        }

        if (before.Length == 0)
        {
            var rest = Pointer().Replace(last, "", 1);
            // a reply that was nothing but the pointer stays as it is: there is nothing better to show
            return rest.Length > 0 ? rest : last;
        }

        // the answer written with the buttons, then written again once they were added: shown once, and a line that only
        // says it is above adds nothing to it
        return last.Length == 0 || Pointer().Replace(last, "", 1).Length == 0 || Repeats(before, last) ? before : $"{before}\n\n{last}";
    }

    /// <summary>A whole answer, not a line on the way to one ("I'll look at its hours and its budget next").</summary>
    private const int WholeAnswer = 400;

    /// <summary>What comes after a whole answer closes it when it is this many times shorter.</summary>
    private const int TimesShorter = 4;

    /// <summary>
    /// The answer, when the model wrote it beside one more lookup (<paramref name="draft"/>) and ended with only a closing
    /// line (<paramref name="last"/>): taking that line for the answer would lose the real one. Empty when
    /// <paramref name="last"/> is an answer of its own.
    /// </summary>
    public static string Drafted(string draft, string last)
        => last.Length > 0 && (PointsAbove(last) || (draft.Length >= WholeAnswer && last.Length * TimesShorter <= draft.Length)) ? draft : "";

    /// <summary>A closing text longer than a closing line that mostly says again what was already written.</summary>
    private const int ClosingLineWords = 12;

    private const double MostlyTheSame = 0.6;

    private static bool Repeats(string before, string last)
    {
        var said = WordsOf(before);
        var again = WordsOf(last);
        return again.Count >= ClosingLineWords && again.Count(said.Contains) >= MostlyTheSame * again.Count;
    }

    private static HashSet<string> WordsOf(string text)
        => Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length >= 4).ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"[\p{L}\p{N}']+")]
    private static partial Regex Word();

    private static bool PointsAbove(string text) => text.Length <= 240 && Pointer().IsMatch(text);
}
