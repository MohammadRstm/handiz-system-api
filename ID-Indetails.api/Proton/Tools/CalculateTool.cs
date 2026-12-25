using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Controllers;

namespace ID_Indetails.api.Proton.Tools;

public sealed record CalculateInput
{
    [Description("The arithmetic to work out, with the figures written in: numbers, + - * / ^ (power) % (remainder), " +
        "parentheses and round(x, digits), abs(x), sqrt(x), min(a, b, …), max(a, b, …), floor(x), ceil(x). " +
        "E.g. \"5352803.57 / 25000\" or \"round((1691417.66 / 5352803.57) * 100, 1)\".")]
    public string Expression { get; init; } = string.Empty;

    [Description("What it works out, in a few words (\"contract value per m²\"), shown back with the result.")]
    public string? Label { get; init; }
}

public sealed record CalculateResult(string? Label, string Expression, decimal Result, string Formatted);

/// <summary>
/// A calculator, so the model never works figures out in its head: per-m² prices, ratios, conversions,
/// rough estimates. It evaluates plain arithmetic only (a small parser, never code) and reads no data.
/// </summary>
public sealed class CalculateTool : ProtonTool<CalculateInput>
{
    public override string Name => "calculate";

    public override string Description =>
        "A calculator: works out an arithmetic expression exactly. Use it for every calculation you need (a price per " +
        "m², a ratio or percentage of figures you were given, a currency conversion at a stated rate, an estimate), " +
        "with the figures the tools or the web gave you written in. Never calculate in your head. It reads no data.";

    // no data of its own, like add_up
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.List));

    public override bool Computes => true;

    /// <summary>A figure the app doesn't have is worked out: a rate, a share, a what-if. Plain totals are add_up.</summary>
    public override bool Analyzes => true;

    protected override Task<ProtonToolOutput> RunAsync(CalculateInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var expression = input.Expression.Trim();
        if (expression.Length is 0 or > 500)
        {
            throw new ProtonToolInputException("Give an expression of up to 500 characters.");
        }

        decimal result;
        try
        {
            result = new Calculator(expression).Evaluate();
        }
        catch (Exception e) when (e is FormatException or OverflowException or DivideByZeroException)
        {
            throw new ProtonToolInputException($"That can't be worked out: {e.Message}");
        }

        var formatted = result.ToString(Math.Abs(result) >= 1000 ? "#,##0.##" : "0.######", CultureInfo.InvariantCulture);
        return Task.FromResult(new ProtonToolOutput(new CalculateResult(input.Label?.Trim(), expression, result, formatted), []));
    }

    /// <summary>A recursive-descent parser over decimals: sum, then product, then power, then unary and atoms.</summary>
    private sealed class Calculator(string text)
    {
        private int _at;

        public decimal Evaluate()
        {
            var value = Sum();
            Skip();
            return _at == text.Length ? value : throw new FormatException($"unexpected '{text[_at]}' at {_at + 1}");
        }

        private decimal Sum()
        {
            var value = Product();
            while (true)
            {
                if (Eat('+')) value += Product();
                else if (Eat('-')) value -= Product();
                else return value;
            }
        }

        private decimal Product()
        {
            var value = Power();
            while (true)
            {
                if (Eat('*') || Eat('×')) value *= Power();
                else if (Eat('/') || Eat('÷')) value /= Power();
                else if (Eat('%')) value %= Power();
                else return value;
            }
        }

        private decimal Power()
        {
            var value = Unary();
            return Eat('^') ? (decimal)Math.Pow((double)value, (double)Power()) : value;
        }

        private decimal Unary()
        {
            if (Eat('-')) return -Unary();
            if (Eat('+')) return Unary();
            return Atom();
        }

        private decimal Atom()
        {
            Skip();
            if (Eat('('))
            {
                var inner = Sum();
                return Eat(')') ? inner : throw new FormatException("a ')' is missing");
            }

            if (_at < text.Length && char.IsLetter(text[_at]))
            {
                var start = _at;
                while (_at < text.Length && char.IsLetter(text[_at])) _at++;
                var name = text[start.._at].ToLowerInvariant();
                if (!Eat('(')) throw new FormatException($"'{name}' needs parentheses");
                var args = new List<decimal> { Sum() };
                while (Eat(',')) args.Add(Sum());
                if (!Eat(')')) throw new FormatException("a ')' is missing");
                return name switch
                {
                    "round" => Math.Round(args[0], args.Count > 1 ? (int)args[1] : 0, MidpointRounding.AwayFromZero),
                    "abs" => Math.Abs(args[0]),
                    "sqrt" => args[0] < 0 ? throw new FormatException("no square root of a negative number") : (decimal)Math.Sqrt((double)args[0]),
                    "min" => args.Min(),
                    "max" => args.Max(),
                    "floor" => Math.Floor(args[0]),
                    "ceil" => Math.Ceiling(args[0]),
                    _ => throw new FormatException($"unknown function '{name}'"),
                };
            }

            var begin = _at;
            while (_at < text.Length)
            {
                var c = text[_at];
                var digitNext = _at + 1 < text.Length && char.IsDigit(text[_at + 1]);
                if (char.IsDigit(c) || (c == '.' && digitNext) || (c == ',' && digitNext && !InArguments())) _at++;
                else break;
            }

            var digits = text[begin.._at].Replace(",", "");
            return digits.Length > 0 && decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                ? number
                : throw new FormatException(_at < text.Length ? $"unexpected '{text[_at]}' at {_at + 1}" : "the expression ends too soon");
        }

        // a comma inside a function's parentheses separates its arguments; elsewhere it groups thousands (1,250,000)
        private bool InArguments()
        {
            var depth = 0;
            for (var i = _at - 1; i >= 0; i--)
            {
                if (text[i] == ')') depth++;
                else if (text[i] == '(' && depth-- == 0) return i > 0 && char.IsLetter(text[i - 1]);
            }

            return false;
        }

        private bool Eat(char c)
        {
            Skip();
            if (_at < text.Length && text[_at] == c)
            {
                _at++;
                return true;
            }

            return false;
        }

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }
    }
}
