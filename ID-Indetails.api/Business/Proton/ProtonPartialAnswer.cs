namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// What the user is told when the model never wrote the answer, even when asked again. The app writes it, so it only
/// says what is known: what became of each change (from its record, never the model's account of it), what was read,
/// that there is no conclusion yet, and any figures Proton noted on the way, marked as unchecked. The chat keeps what was
/// read, so "carry on" picks up from there.
/// </summary>
public static class ProtonPartialAnswer
{
    /// <summary>Nothing was read and nothing was written: there is nothing to tell.</summary>
    public const string Nothing = "I couldn't put an answer together. Please try asking another way.";

    private const int MaxNamed = 8;
    private const int MaxNotes = 3;
    private const int MaxNoteLength = 400;

    /// <param name="cut">The answer as far as it was written when it was cut off, if it was.</param>
    /// <param name="read">The names on screen of what was read, in order.</param>
    /// <param name="notes">What the model wrote between lookups.</param>
    /// <param name="became">What became of each change, card, saved note and follow-up of the question, a line each.</param>
    public static string Write(string? cut, IEnumerable<string> read, IEnumerable<string> notes, IReadOnlyList<string> became)
    {
        var record = became.Count == 0 ? null : string.Join("\n", became.Select(line => $"- {line.ReplaceLineEndings(" ").Trim()}"));
        if (!string.IsNullOrWhiteSpace(cut))
        {
            return $"{cut.TrimEnd()}…\n\nI was cut off here, so this answer isn't finished. " +
                   (record is null ? "" : $"What became of each change:\n{record}\n\n") +
                   "Ask me to carry on and I'll pick it up from what I've already read.";
        }

        var names = read.Distinct(StringComparer.Ordinal).ToList();
        if (record is not null)
        {
            return $"I couldn't finish writing this answer. What became of each change:\n{record}" +
                   (names.Count == 0 ? "" : $"\n\nI had also read: {Named(names)}. Ask me to carry on with the rest.");
        }

        if (names.Count == 0)
        {
            return Nothing;
        }

        var parts = new List<string>
        {
            "I looked into this but couldn't finish, so I don't have a conclusion to give you yet.",
            $"What I read: {Named(names)}.",
        };

        // only the notes that hold a figure: the rest is "let me check the invoices"
        var found = notes.Where(n => n.Any(char.IsDigit)).TakeLast(MaxNotes).Select(n => $"- {Short(n)}").ToList();
        if (found.Count > 0)
        {
            parts.Add("What I noted on the way, not checked yet:\n" + string.Join("\n", found));
        }

        parts.Add("Ask me to carry on and I'll pick up from what I've already read, or ask for one part of it at a time.");
        return string.Join("\n\n", parts);
    }

    private static string Named(List<string> names)
        => string.Join(", ", names.Take(MaxNamed)) + (names.Count > MaxNamed ? $" and {names.Count - MaxNamed} more" : "");

    private static string Short(string note)
    {
        var line = note.ReplaceLineEndings(" ").Trim();
        return line.Length <= MaxNoteLength ? line : line[..MaxNoteLength] + "…";
    }
}
