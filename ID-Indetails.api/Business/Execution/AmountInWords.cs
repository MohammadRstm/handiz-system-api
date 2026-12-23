using System.Globalization;

namespace ID_Indetails.api.Business.Execution;

/// <summary>
/// An amount written out in words, in Arabic and in English, as a supplier order's "an amount of only"
/// ("فقط ثمانمائة وتسعة وسبعون دولاراً أمريكياً لا غير"). Dollars carry their cents; pounds are whole.
/// </summary>
public static class AmountInWords
{
    public static (string Arabic, string English) Write(decimal amount, string currency)
    {
        var rounded = Math.Round(Math.Abs(amount), SupplierOrderRules.Decimals(currency), MidpointRounding.AwayFromZero);
        var whole = (long)decimal.Truncate(rounded);
        var cents = (int)((rounded - whole) * 100);
        var minus = amount < 0;
        return (Arabic(whole, cents, currency, minus), English(whole, cents, currency, minus));
    }

    private static string Arabic(long whole, int cents, string currency, bool minus)
    {
        var unit = currency == SupplierOrderRules.Lbp ? "ليرة لبنانية" : "دولار أمريكي";
        var words = $"فقط {(minus ? "سالب " : "")}{ArabicNumber(whole)} {unit}";
        if (cents > 0)
        {
            words += $" و{ArabicNumber(cents)} سنت";
        }

        return words + " لا غير";
    }

    private static string English(long whole, int cents, string currency, bool minus)
    {
        var unit = currency == SupplierOrderRules.Lbp ? "Lebanese pounds" : "US dollars";
        var words = $"{(minus ? "minus " : "")}{EnglishNumber(whole)} {unit}";
        if (cents > 0)
        {
            words += $" and {EnglishNumber(cents)} cents";
        }

        words += " only";
        return char.ToUpper(words[0], CultureInfo.InvariantCulture) + words[1..];
    }

    private static readonly string[] ArOnes = ["", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة"];

    private static readonly string[] ArTeens =
        ["عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر", "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر"];

    private static readonly string[] ArTens = ["", "", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون"];

    private static readonly string[] ArHundreds =
        ["", "مائة", "مائتان", "ثلاثمائة", "أربعمائة", "خمسمائة", "ستمائة", "سبعمائة", "ثمانمائة", "تسعمائة"];

    /// <summary>One, two, three to ten, and eleven or more of a scale: ألف، ألفان، آلاف، ألف.</summary>
    private static readonly (long Size, string One, string Two, string Few, string Many)[] ArScales =
    [
        (1_000_000_000_000, "تريليون", "تريليونان", "تريليونات", "تريليون"),
        (1_000_000_000, "مليار", "ملياران", "مليارات", "مليار"),
        (1_000_000, "مليون", "مليونان", "ملايين", "مليون"),
        (1_000, "ألف", "ألفان", "آلاف", "ألف"),
    ];

    public static string ArabicNumber(long n)
    {
        if (n == 0)
        {
            return "صفر";
        }

        var parts = new List<string>();
        foreach (var (size, one, two, few, many) in ArScales)
        {
            var count = n / size;
            n %= size;
            if (count == 0)
            {
                continue;
            }

            parts.Add(count switch
            {
                1 => one,
                2 => two,
                <= 10 => $"{ArabicNumber(count)} {few}",
                _ => $"{ArabicNumber(count)} {many}",
            });
        }

        if (n > 0)
        {
            parts.Add(ArabicBelowThousand((int)n));
        }

        return string.Join(" و", parts);
    }

    private static string ArabicBelowThousand(int n)
    {
        var parts = new List<string>();
        if (n >= 100)
        {
            parts.Add(ArHundreds[n / 100]);
            n %= 100;
        }

        if (n >= 20)
        {
            parts.Add(n % 10 == 0 ? ArTens[n / 10] : $"{ArOnes[n % 10]} و{ArTens[n / 10]}");
        }
        else if (n >= 10)
        {
            parts.Add(ArTeens[n - 10]);
        }
        else if (n > 0)
        {
            parts.Add(ArOnes[n]);
        }

        return string.Join(" و", parts);
    }

    private static readonly string[] EnSmall =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];

    private static readonly string[] EnTens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static readonly (long Size, string Name)[] EnScales =
        [(1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1_000, "thousand")];

    public static string EnglishNumber(long n)
    {
        if (n < 20)
        {
            return EnSmall[n];
        }

        var parts = new List<string>();
        foreach (var (size, name) in EnScales)
        {
            if (n >= size)
            {
                parts.Add($"{EnglishNumber(n / size)} {name}");
                n %= size;
            }
        }

        if (n >= 100)
        {
            parts.Add($"{EnSmall[n / 100]} hundred");
            n %= 100;
        }

        if (n > 0)
        {
            parts.Add(n < 20 ? EnSmall[n] : n % 10 == 0 ? EnTens[n / 10] : $"{EnTens[n / 10]}-{EnSmall[n % 10]}");
        }

        return string.Join(" ", parts);
    }
}
