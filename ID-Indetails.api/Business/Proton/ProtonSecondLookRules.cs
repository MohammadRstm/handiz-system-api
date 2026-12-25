using System.Text.Json;
using System.Text.Json.Serialization;

namespace ID_Indetails.api.Business.Proton;

/// <summary>A statement of an answer that a second look calls wrong, and what shows it.</summary>
public sealed record ProtonDoubt(string Says, string Right, string ShownBy);

/// <summary>Words of an answer and what takes their place.</summary>
public sealed record ProtonCorrection(string Find, string Replace);

/// <summary>
/// What may come of a second look at an analytical answer (docs/proton.md, "The second look"): a few words replaced
/// where they stand, and nothing else. Anything unclear in what the models sent back leaves the answer as it was.
/// </summary>
public static class ProtonSecondLookRules
{
    /// <summary>An answer shorter than this says one thing, which its lookup gave it.</summary>
    private const int ShortestAnswer = 200;

    /// <summary>More than this and it isn't a correction any more but another answer.</summary>
    private const int MostCorrections = 6;

    private const int LongestReplacement = 600;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Doubts([property: JsonPropertyName("wrong")] IReadOnlyList<Doubt?>? Wrong);

    private sealed record Doubt(
        [property: JsonPropertyName("says")] string? Says, [property: JsonPropertyName("right")] string? Right, [property: JsonPropertyName("shown_by")] string? ShownBy);

    private sealed record Edits([property: JsonPropertyName("edits")] IReadOnlyList<Edit?>? All);

    private sealed record Edit([property: JsonPropertyName("find")] string? Find, [property: JsonPropertyName("replace")] string? Replace);

    /// <summary>Whether an answer says enough for a second look to find anything: more than a line, with figures in it.</summary>
    public static bool IsWorthALook(string answer) => answer.Length >= ShortestAnswer && answer.Any(char.IsAsciiDigit);

    /// <summary>The statements called wrong; none when the reply can't be read or only repeats the answer.</summary>
    public static IReadOnlyList<ProtonDoubt> DoubtsIn(string reply)
        => (Read<Doubts>(reply)?.Wrong ?? [])
            .Where(d => !string.IsNullOrWhiteSpace(d?.Says) && !string.IsNullOrWhiteSpace(d.Right) && d.Says.Trim() != d.Right.Trim())
            .Select(d => new ProtonDoubt(d!.Says!.Trim(), d.Right!.Trim(), d.ShownBy?.Trim() ?? ""))
            .ToList();

    /// <summary>
    /// The answer with the corrections that can be made: words that stand in it exactly once, replaced by ones that bring
    /// in no figure the lookups don't hold.
    /// </summary>
    /// <param name="given">Everything the answer could rest on (<see cref="ProtonFigureCheck"/>).</param>
    public static (string Answer, IReadOnlyList<ProtonCorrection> Made) Correct(string answer, string reply, IReadOnlyCollection<string> given)
    {
        var edits = (Read<Edits>(reply)?.All ?? []).Where(e => !string.IsNullOrWhiteSpace(e?.Find) && e.Replace is not null).ToList();
        var made = new List<ProtonCorrection>();
        if (edits.Count is 0 or > MostCorrections)
        {
            return (answer, made);
        }

        var untraced = ProtonFigureCheck.Of(answer, given).Untraced;
        foreach (var (find, replace) in edits.Select(e => (e!.Find!.Trim(), e.Replace!.Trim())))
        {
            var at = answer.IndexOf(find, StringComparison.Ordinal);
            if (find == replace || replace.Length > LongestReplacement || at < 0 || answer.IndexOf(find, at + 1, StringComparison.Ordinal) >= 0)
            {
                continue;
            }

            var corrected = string.Concat(answer.AsSpan(0, at), replace, answer.AsSpan(at + find.Length)).Trim();
            var left = ProtonFigureCheck.Of(corrected, given).Untraced;
            if (left > untraced || !IsWorthALook(corrected))
            {
                continue;
            }

            (answer, untraced) = (corrected, left);
            made.Add(new ProtonCorrection(find, replace));
        }

        return (answer, made);
    }

    /// <summary>The object in a reply, with or without words or a code fence around it; null when there is none.</summary>
    private static T? Read<T>(string reply) where T : class
    {
        var (from, to) = (reply.IndexOf('{', StringComparison.Ordinal), reply.LastIndexOf('}'));
        if (from < 0 || to < from)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(reply.AsSpan(from, to - from + 1), Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
