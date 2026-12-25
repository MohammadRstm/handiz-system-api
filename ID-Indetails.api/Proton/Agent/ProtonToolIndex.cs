using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// Finds tools by what they do, for <see cref="ProtonToolSearch"/>. A tool's exact name finds that tool alone; other
/// words are ranked the BM25 way (rare words count more, a word repeated counts less each time), its name's words above
/// its description's and those above its inputs'. The same words always find the same tools, and it searches only the
/// tools it is given.
/// </summary>
public sealed partial class ProtonToolIndex
{
    public const int DefaultResults = 5;

    public const int MaxResults = 10;

    /// <summary>What a word weighs where it stands.</summary>
    private const double InName = 4, InDescription = 1, InInputs = 0.3;

    /// <summary>A description that says a word three times is no more about it than one that says it twice.</summary>
    private const int CountedInDescription = 2;

    /// <summary>BM25's own settings: how soon a repeated word stops counting, and how much a long text is held against it.</summary>
    private const double Saturation = 1.4, LengthPenalty = 0.4;

    /// <summary>A tool that prepares a change is rarely what a question is after, unless its words ask for one.</summary>
    private const double ChangeNotAskedFor = 0.35;

    /// <summary>Results this far below the best one only add tokens.</summary>
    private const double WorthReturning = 0.35;

    /// <summary>How the name of a tool that prepares a change starts.</summary>
    public const string ChangePrefix = "propose_";

    private static readonly HashSet<string> Skipped =
    [
        .. ("a an the of for to in on at and or is are was were be been it its this that these those what which who whom how when where why do does did " +
            "has have had we our us you your i me my mine get list read look give show tell all any each every with by from as not no use tool tools about into " +
            "than then them they their there can could will would should if so also only one see say said").Split(' '),
    ];

    /// <summary>Words that ask for a change, as <see cref="Stem"/> leaves them.</summary>
    private static readonly HashSet<string> Changing =
    [
        .. ("propose add create make new change edit update set delete remove send record approve decline cancel archive invite schedule publish mark move " +
            "rename submit draft prepare restore assign").Split(' ').Select(Stem),
    ];

    private static readonly ConcurrentDictionary<(string Name, string Description), IReadOnlyDictionary<string, double>> Weighed = new();

    private readonly Dictionary<string, IReadOnlyDictionary<string, double>> _tools;
    private readonly Dictionary<string, int> _toolsWith = new(StringComparer.Ordinal);
    private readonly double _usualLength;

    public ProtonToolIndex(IEnumerable<IProtonTool> tools)
    {
        _tools = tools.ToDictionary(t => t.Name, WordsOf, StringComparer.Ordinal);
        foreach (var word in _tools.Values.SelectMany(w => w.Keys))
        {
            _toolsWith[word] = _toolsWith.GetValueOrDefault(word) + 1;
        }

        _usualLength = _tools.Count == 0 ? 1 : _tools.Values.Average(w => w.Values.Sum());
    }

    /// <summary>The tools for these words, best first; none when no word of them is known.</summary>
    public IReadOnlyList<string> Find(string query, int? limit = null)
    {
        var most = Math.Clamp(limit ?? DefaultResults, 1, MaxResults);
        // an exact name, or a change's name without its prefix, as the list of tools writes it
        var named = NameLike().Matches(query.ToLowerInvariant()).Select(m => m.Value)
            .Select(w => _tools.ContainsKey(w) ? w : ChangePrefix + w)
            .Where(_tools.ContainsKey)
            .Distinct().Take(MaxResults).ToList();
        if (named.Count > 0)
        {
            return named;
        }

        var words = Words(query).Distinct().ToList();
        var asksForChange = words.Any(Changing.Contains);
        words.Remove(Stem("propose"));
        var scored = _tools
            .Select(t => (Name: t.Key, Score: Score(words, t.Value) * (asksForChange || !t.Key.StartsWith(ChangePrefix, StringComparison.Ordinal) ? 1 : ChangeNotAskedFor)))
            .Where(t => t.Score > 0)
            .OrderByDescending(t => t.Score).ThenBy(t => t.Name, StringComparer.Ordinal)
            .Take(most)
            .ToList();
        return scored.Where(t => t.Score >= scored[0].Score * WorthReturning).Select(t => t.Name).ToList();
    }

    private double Score(IReadOnlyList<string> words, IReadOnlyDictionary<string, double> tool)
    {
        var length = LengthPenalty * tool.Values.Sum() / _usualLength + 1 - LengthPenalty;
        return words.Where(tool.ContainsKey).Sum(word =>
        {
            var with = _toolsWith[word];
            var rare = Math.Log(1 + (_tools.Count - with + 0.5) / (with + 0.5));
            return rare * tool[word] * (Saturation + 1) / (tool[word] + Saturation * length);
        });
    }

    private static IReadOnlyDictionary<string, double> WordsOf(IProtonTool tool) => Weighed.GetOrAdd((tool.Name, tool.Description), _ =>
    {
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        void Add(string word, double weight) => weights[word] = weights.GetValueOrDefault(word) + weight;
        foreach (var word in Words(tool.Name).Distinct())
        {
            Add(word, InName);
        }

        foreach (var word in Words(tool.Description).GroupBy(w => w))
        {
            Add(word.Key, InDescription * Math.Min(word.Count(), CountedInDescription));
        }

        var inputs = tool.InputSchema["properties"]?.AsObject() ?? [];
        foreach (var word in inputs.SelectMany(p => Words(p.Key).Concat(Words((p.Value as JsonObject)?["description"]?.GetValue<string>() ?? ""))).Distinct())
        {
            Add(word, InInputs);
        }

        return weights;
    });

    /// <summary>The words that count in a text, each in the one form its plural and its tenses share.</summary>
    internal static IEnumerable<string> Words(string text)
        => Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => !Skipped.Contains(w)).Select(Stem);

    /// <summary>One form for "invoice" and "invoices", "schedule", "scheduled" and "scheduling": rough, and the same on both sides.</summary>
    private static string Stem(string word)
    {
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal))
        {
            word = $"{word[..^3]}y";
        }
        else if (word.Length > 5 && word.EndsWith("ing", StringComparison.Ordinal))
        {
            word = word[..^3];
        }
        else if (word.Length > 4 && word.EndsWith("ed", StringComparison.Ordinal))
        {
            word = word[..^2];
        }
        else if (word.Length > 3 && word[^1] == 's' && word[^2] is not ('s' or 'u'))
        {
            word = word[..^1];
        }

        if (word.Length > 4 && word[^1] == 'e')
        {
            word = word[..^1];
        }

        return word.Length > 3 && word[^1] == word[^2] && !"aeiou".Contains(word[^1]) ? word[..^1] : word;
    }

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex Word();

    [GeneratedRegex("[a-z0-9]+(?:_[a-z0-9]+)+")]
    private static partial Regex NameLike();
}
