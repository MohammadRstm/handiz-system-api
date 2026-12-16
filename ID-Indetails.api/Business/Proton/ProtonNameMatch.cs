namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// How alike two names are, for a name typed or heard wrong ("Kafe Rauda" for Cafe Rawda): each word asked for is
/// paired with the closest word of the name, by the letters that would have to change, and the two are also compared as
/// one run of letters. Only used when the exact search
/// found nothing, and what it finds is offered as a guess, never taken as the record.
/// </summary>
public static class ProtonNameMatch
{
    /// <summary>At or above this a name is close enough to offer: about one letter wrong in four.</summary>
    public const double CloseEnough = 0.7;

    /// <summary>0 (nothing alike) to 1 (the same words): the better of the word-by-word average and the two names compared whole.</summary>
    public static double Similarity(string asked, string name)
    {
        var askedWords = Words(asked);
        var nameWords = Words(name);
        if (askedWords.Count == 0 || nameWords.Count == 0)
        {
            return 0;
        }

        // word by word, so the order doesn't matter; and as one run of letters, so "fitout" still meets "fit-out"
        var byWord = askedWords.Average(a => nameWords.Max(n => WordSimilarity(a, n)));
        var asOne = WordSimilarity(string.Concat(askedWords), string.Concat(nameWords));
        return Math.Max(byWord, asOne);
    }

    /// <summary>The names close enough to what was asked for, closest first.</summary>
    public static IReadOnlyList<T> Closest<T>(string asked, IEnumerable<T> candidates, Func<T, string> nameOf, int take)
        => candidates
            .Select(c => (Candidate: c, Score: Similarity(asked, nameOf(c))))
            .Where(x => x.Score >= CloseEnough)
            .OrderByDescending(x => x.Score)
            .Take(take)
            .Select(x => x.Candidate)
            .ToList();

    private static List<string> Words(string text)
        => text.ToLowerInvariant()
            .Split([' ', ',', '.', '-', '_', '\'', '"', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .ToList();

    private static double WordSimilarity(string a, string b)
        => 1 - (double)Distance(a, b) / Math.Max(a.Length, b.Length);

    /// <summary>Levenshtein distance: the letters to add, drop or swap to turn one word into the other.</summary>
    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var swap = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(swap, Math.Min(previous[j] + 1, current[j - 1] + 1));
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
