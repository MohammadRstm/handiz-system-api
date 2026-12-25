using System.Globalization;
using System.Text.RegularExpressions;

namespace ID_Indetails.api.Business.Proton;

/// <summary>How many of an answer's figures were checked, and how many nothing it was given holds.</summary>
public sealed record ProtonFigures(int Checked, int Untraced);

/// <summary>
/// Whether the figures in an answer come from somewhere: a lookup, the question, or a total of figures the answer shows.
/// It asks no model and changes no answer. One it can't trace is often an estimate the model worked out itself, and a
/// small wrong one can pass, since it equals some other number: a signal over many answers, not a verdict on one.
/// </summary>
public static partial class ProtonFigureCheck
{
    /// <summary>Whole numbers up to here are counts and places in a list, too common to tell apart.</summary>
    private const double Common = 20;

    /// <summary>How many figures listed side by side may add up to another.</summary>
    private const int MostAdded = 8;

    /// <summary>A round figure in words ("about 2,940") is as exact as its last digit that isn't zero, and never looser than this.</summary>
    private const double RoundedWithin = 0.005;

    private readonly record struct Figure(double Value, double Within);

    [GeneratedRegex(@"(?<![\w.])-?\$?(?<n>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)\s?(?<unit>k|K|M|m²|%)?(?!\w)")]
    private static partial Regex Written();

    [GeneratedRegex(@"(?<![\w.])-?(?<n>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)(?<k>\s?k\b)?")]
    private static partial Regex Given();

    private const string Months = "January|February|March|April|May|June|July|August|September|October|November|December|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept|Sep|Oct|Nov|Dec";

    /// <summary>Codes, dates, years and times: numbers, but not figures.</summary>
    [GeneratedRegex(@"\b[A-Z]{2,}[-\d][\w-]*|\b\d{4}-\d{2}-\d{2}\b|\b\d{1,2}(?:st|nd|rd|th)?(?:\s?[-–]\s?\d{1,2})?\s(?:" + Months + @")\b(?:\s20\d\d)?|\b(?:" + Months + @")\s\d{1,2}(?:,?\s20\d\d)?\b|\b20\d\d\b|\b\d{1,2}:\d\d\b")]
    private static partial Regex NotFigures();

    public static ProtonFigures Of(string answer, IEnumerable<string> given)
    {
        var known = given.SelectMany(NumbersIn).Distinct().Order().ToArray();
        var figures = FiguresIn(answer).ToList();
        return new ProtonFigures(figures.Count, figures.Where((f, i) => !Has(known, f) && !WorkedOut(figures, i)).Count());
    }

    private static IEnumerable<double> NumbersIn(string text)
        => Given().Matches(text).Select(m => Parse(m.Groups["n"].Value) * (m.Groups["k"].Success ? 1_000 : 1));

    private static IEnumerable<Figure> FiguresIn(string answer)
    {
        foreach (Match match in Written().Matches(NotFigures().Replace(answer, "")))
        {
            var digits = match.Groups["n"].Value;
            var unit = match.Groups["unit"].Value;
            var value = Parse(digits);
            var decimals = digits.Contains('.') ? digits.Length - digits.IndexOf('.') - 1 : 0;
            var scale = unit is "k" or "K" ? 1_000 : unit == "M" ? 1_000_000 : 1;
            if (scale == 1 && decimals == 0 && unit != "%" && value <= Common)
            {
                continue;
            }

            // a hair over half its last digit, for a half that was rounded either way
            var within = 0.51 * Math.Pow(10, -decimals) * scale;
            yield return new Figure(value * scale, scale == 1 && decimals == 0 && value >= 1_000 ? Math.Max(within, Rounded(value)) : within);
        }
    }

    private static double Rounded(double value)
    {
        var unit = 1d;
        while (value % (unit * 10) == 0)
        {
            unit *= 10;
        }

        return Math.Min(unit / 2, value * RoundedWithin);
    }

    private static bool Has(double[] known, Figure figure)
    {
        var at = Array.BinarySearch(known, figure.Value - figure.Within);
        at = at < 0 ? ~at : at;
        return at < known.Length && known[at] <= figure.Value + figure.Within;
    }

    /// <summary>The sum or the difference of two other figures in the answer, or the total of some listed side by side.</summary>
    private static bool WorkedOut(List<Figure> figures, int index)
    {
        var figure = figures[index];
        var others = figures.Where((_, i) => i != index).ToList();
        bool Is(double value, double within) => Math.Abs(value - figure.Value) <= within + figure.Within;

        for (var i = 0; i < others.Count; i++)
        {
            for (var j = i + 1; j < others.Count; j++)
            {
                var within = others[i].Within + others[j].Within;
                if (Is(others[i].Value + others[j].Value, within) || Is(Math.Abs(others[i].Value - others[j].Value), within))
                {
                    return true;
                }
            }

            var (total, loose) = (others[i].Value, others[i].Within);
            foreach (var next in others.Skip(i + 1).Take(MostAdded - 1))
            {
                (total, loose) = (total + next.Value, loose + next.Within);
                if (Is(total, loose))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static double Parse(string digits) => double.Parse(digits.Replace(",", "", StringComparison.Ordinal), CultureInfo.InvariantCulture);
}
