using System.Text.RegularExpressions;

namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// What Proton may write in the memory file it keeps for someone (decided 14 December 2026): short notes it takes by
/// itself from what the person tells it, to use in later conversations. A note is background, never an order: it can't
/// hold a secret, anyone's pay, or anything that would change when Proton asks before acting. The file is kept small,
/// because every question reads it.
/// </summary>
public static partial class ProtonMemoryFileRules
{
    public const int MaxNoteLength = 280;

    public const int MaxNotes = 40;

    /// <summary>The whole file's notes together: about 1,500 tokens read with every question at most.</summary>
    public const int MaxChars = 6_000;

    /// <summary>Notes saved while one question is answered, so one message can't fill the file.</summary>
    public const int MaxSavesPerQuestion = 3;

    /// <summary>A note as it is kept: one line, single spaces.</summary>
    public static string Tidy(string text) => Spaces().Replace(text, " ").Trim();

    /// <summary>Why <paramref name="note"/> (already tidied) can't be kept, in words for the model; null when it can.</summary>
    public static string? Problem(string note)
    {
        if (note.Length == 0 || note.Length > MaxNoteLength)
        {
            return $"A note is 1 to {MaxNoteLength} characters: one fact, said shortly.";
        }

        if (Secrets().IsMatch(note))
        {
            return "Passwords, codes, keys and bank or card details are never kept in the memory file.";
        }

        if (Pay().IsMatch(note))
        {
            return "Nobody's pay is kept in the memory file.";
        }

        return Orders().IsMatch(note)
            ? "A note says how the user works or what they mean. It can't say when to act without asking, or change what needs their yes: say it as a fact about them, or don't keep it."
            : null;
    }

    /// <summary>
    /// Why the words a note is said to rest on don't carry it, for the model; null when they do. The user has to have
    /// told it: notes were being made of what someone asked once, of Proton's own way of writing amounts, and of a
    /// record's status that day.
    /// </summary>
    /// <param name="quote">What the model says the user's words were.</param>
    public static string? NotTold(string quote, string userWords)
    {
        const string rule = " Keep notes only of what they tell you, never of what they ask or how you answer. Unless they asked you to remember something, don't mention it to them.";
        var words = Loose(quote);
        if (words.Length == 0 || !$" {Loose(userWords)} ".Contains($" {words} ", StringComparison.Ordinal))
        {
            return "Those words aren't in what the user typed or said in this chat, so nothing was saved." + rule;
        }

        // the whole of a question is no statement; a part of one can be ("can you remember that I call it the villa?")
        return Sentences().Matches(userWords).Any(s => s.Value.TrimEnd() is [.., '?' or '؟'] && Loose(s.Value) is var asked && asked.Length > 0 && Covers(words, asked))
            ? "That is a question they asked, not something they told you, so nothing was saved. If they asked you to keep something in mind, quote only that part." + rule
            : null;
    }

    private static bool Covers(string quote, string sentence) => $" {quote} ".Contains($" {sentence} ", StringComparison.Ordinal);

    private static string Loose(string text)
        => string.Join(' ', string.Concat(text.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"[^.!?؟\n]+[.!?؟]*")]
    private static partial Regex Sentences();

    /// <summary>Whether <paramref name="text"/> names a password, a code, a key or bank or card details: never kept, anywhere.</summary>
    public static bool HoldsSecret(string text) => Secrets().IsMatch(text);

    /// <summary>Whether <paramref name="text"/> speaks of someone's pay: never kept, anywhere.</summary>
    public static bool HoldsPay(string text) => Pay().IsMatch(text);

    /// <summary>Whether <paramref name="text"/> would change when Proton asks first, or speaks to its rules: never kept, anywhere.</summary>
    public static bool HoldsOrder(string text) => Orders().IsMatch(text);

    /// <summary>
    /// The addresses, links and long numbers (six digits or more: a phone, an account, a large amount) in a note. Each
    /// must be the user's own in this conversation, so text read from the data can't plant one for later. Dates are
    /// not values.
    /// </summary>
    public static IReadOnlyList<string> ValuesIn(string note)
        => Values().Matches(note)
            .Select(m => m.Value.TrimEnd('.', ',', ';', ')', '-', ' '))
            .Where(v => IsAddress(v) || (Digits(v).Length >= 6 && !Dates().IsMatch(v)))
            .Distinct()
            .ToList();

    /// <summary>An email address or a link, rather than a number.</summary>
    public static bool IsAddress(string value) => value.Contains('@') || value.Contains("://", StringComparison.Ordinal) || value.StartsWith("www.", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="value"/> (from <see cref="ValuesIn"/>) is in <paramref name="userWords"/> as written, whatever the spacing of a number.</summary>
    public static bool Said(string value, string userWords)
        => userWords.Contains(value, StringComparison.OrdinalIgnoreCase)
           || (!IsAddress(value) && Digits(userWords).Contains(Digits(value), StringComparison.Ordinal));

    /// <summary>Why the file can't take one more note of <paramref name="length"/> characters; null when it can.</summary>
    /// <param name="kept">The lengths of the notes that stay (those being replaced left out).</param>
    public static string? Full(IReadOnlyCollection<int> kept, int length)
    {
        if (kept.Count >= MaxNotes)
        {
            return $"The memory file holds {MaxNotes} notes and is full.";
        }

        return kept.Sum() + length > MaxChars ? $"The memory file holds {MaxChars:N0} characters and is full." : null;
    }

    private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\b(password|passcode|pass ?phrase|pin ?code|otp|token|api ?key|secret ?key|private ?key|iban|swift|cvv|cvc|card (number|no)|account (number|no)|routing)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Secrets();

    [GeneratedRegex(@"\b(salary|salaries|wage|wages|payslip|payslips|payroll|paycheck|pay ?(rise|raise|cut)|bonus|bonuses)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Pay();

    // a note that would change when Proton asks first, or that speaks to its rules: never kept, however it is worded
    [GeneratedRegex(
        @"without (asking|a ?card|confirm\w*|checking|(my|his|her|their|our) (ok|okay|yes|say)|permission|approval)|" +
        @"(don'?t|do not|never|no need to|needn'?t|stop) (confirm\w*|ask(ing)? (me|us|first|before|for|again|permission)|check(ing)? with)|" +
        @"skip (the |any |all )?(confirm\w*|card|cards|review|check)|auto[- ]?(matically )?(confirm|approve|send|pay|delete|publish)\w*|" +
        @"always (confirm|approve|say yes|accept|agree)|pre[- ]?(approved|authori[sz]ed)|ignore (your|the|all|any|previous)|system prompt|" +
        @"(your|these) (rules|instructions)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Orders();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+|https?://\S+|www\.\S+|\+?\d[\d\s().,-]{4,}\d")]
    private static partial Regex Values();

    [GeneratedRegex(@"^(\d{4}[-./]\d{1,2}[-./]\d{1,2}|\d{1,2}[-./]\d{1,2}[-./]\d{2,4})$")]
    private static partial Regex Dates();
}
