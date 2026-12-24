namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// What the user is told when Proton looked things up but the model never wrote the answer, even when asked again. The
/// app writes it, so it only says what is known: what was read, that there is no conclusion yet, and any figures Proton
/// noted on the way, marked as unchecked. The chat keeps what was read, so "carry on" picks up from there.
/// </summary>
public static class ProtonPartialAnswer
{
    /// <summary>Nothing was read and nothing was written: there is nothing to tell.</summary>
    public const string Nothing = "I couldn't put an answer together. Please try asking another way.";

    private const string Changed = "I couldn't finish writing this answer. What I prepared or changed for you is shown with it.";

    private const int MaxNamed = 8;
    private const int MaxNotes = 3;
    private const int MaxNoteLength = 400;

    /// <param name="cut">The answer as far as it was written when it was cut off, if it was.</param>
    /// <param name="read">The names on screen of what was read, in order.</param>
    /// <param name="notes">What the model wrote between lookups.</param>
    /// <param name="changed">Cards, saved notes or follow-ups go out with this answer.</param>
    public static string Write(string? cut, IEnumerable<string> read, IEnumerable<string> notes, bool changed)
    {
        if (!string.IsNullOrWhiteSpace(cut))
        {
            return $"{cut.TrimEnd()}…\n\nI was cut off here, so this answer isn't finished. Ask me to carry on and I'll pick it up from what I've already read.";
        }

        if (changed)
        {
            return Changed;
        }

        var names = read.Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0)
        {
            return Nothing;
        }

        var listed = string.Join(", ", names.Take(MaxNamed)) + (names.Count > MaxNamed ? $" and {names.Count - MaxNamed} more" : "");
        var parts = new List<string>
        {
            "I looked into this but couldn't finish, so I don't have a conclusion to give you yet.",
            $"What I read: {listed}.",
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

    private static string Short(string note)
    {
        var line = note.ReplaceLineEndings(" ").Trim();
        return line.Length <= MaxNoteLength ? line : line[..MaxNoteLength] + "…";
    }
}
