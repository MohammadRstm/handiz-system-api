using System.Globalization;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>
/// Which rows of a dataset have the most and the least of each figure, worked out here and told to the model with the
/// result. Most of what was still wrong in Proton's answers was a "biggest", an "oldest" or a "second" picked by eye
/// from a list that said otherwise.
/// </summary>
public static class ProtonExtremes
{
    /// <summary>With fewer rows there is nothing to pick from.</summary>
    public const int MinRows = 4;

    private const int MaxColumns = 6;
    private const int Named = 3;

    /// <returns>One line a figure ("cost: most Villa Mounir 48,200 USD, then …; least …"); null when there is nothing to rank.</returns>
    public static IReadOnlyList<string>? Of(ProtonDataset dataset)
    {
        // a period that isn't over can't be the least of anything yet
        var rows = dataset.Rows.Where(r => !r.Partial).ToList();
        if (dataset.Compared || rows.Count < MinRows)
        {
            return null;
        }

        var lines = dataset.Columns
            .Select((column, i) => (Column: column, Index: i))
            .Where(c => c.Column.IsNumber)
            .Take(MaxColumns)
            .Select(c => Line(c.Column, c.Index, dataset.Columns[0].Kind, rows))
            .OfType<string>()
            .ToList();
        if (lines.Count == 0)
        {
            return null;
        }

        if (!dataset.Complete)
        {
            lines.Insert(0, $"Only among the {dataset.Rows.Count} rows given here, not all {dataset.Total}");
        }

        if (dataset.Rows.Count > rows.Count)
        {
            lines.Insert(0, $"Left out, not over yet: {string.Join(", ", dataset.Rows.Where(r => r.Partial).Select(r => Label(r.Cells[0], dataset.Columns[0].Kind)))}");
        }

        return lines;
    }

    private static string? Line(ProtonColumn column, int index, ProtonColumnKind names, IReadOnlyList<ProtonDataRow> rows)
    {
        var ranked = rows
            .Select(r => (Row: r, Value: r.Cells[index].Number))
            .Where(r => r.Value is not null)
            .OrderByDescending(r => r.Value)
            .Select(r => (Name: Label(r.Row.Cells[0], names), Value: r.Value!.Value))
            .ToList();
        if (ranked.Count < MinRows || ranked[0].Value == ranked[^1].Value)
        {
            return null;
        }

        var most = ranked.TakeWhile((r, i) => i < Named && r.Value > ranked[^1].Value).Select(r => $"{r.Name} {Figure(r.Value, column.Unit)}");
        var least = ranked.Where(r => r.Value == ranked[^1].Value).ToList();
        return $"{column.Key}: most {string.Join(", then ", most)}; least "
            + (least.Count == 1 ? $"{least[0].Name} {Figure(least[0].Value, column.Unit)}" : $"{Figure(least[0].Value, column.Unit)}, shared by {least.Count}");
    }

    private static string Label(ProtonCell cell, ProtonColumnKind kind) => cell switch
    {
        { Text: { } text } => text,
        { Date: { } month } when kind == ProtonColumnKind.Month => month.ToString("MMM yyyy", CultureInfo.InvariantCulture),
        { Date: { } day } => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
        _ => "(no name)",
    };

    private static string Figure(decimal value, ProtonUnit? unit)
    {
        var number = value.ToString("#,0.##", CultureInfo.InvariantCulture);
        return unit switch
        {
            ProtonUnit.Usd => $"{number} USD",
            ProtonUnit.Hours => $"{number} h",
            ProtonUnit.Percent => $"{number}%",
            ProtonUnit.Days => $"{number} days",
            _ => number,
        };
    }
}
