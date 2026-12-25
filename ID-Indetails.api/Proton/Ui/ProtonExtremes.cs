using System.Globalization;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>
/// Which rows of a dataset have the most and the least of each figure, worked out here and told to the model with the
/// result. Most of what was still wrong in Proton's answers was a "biggest", an "oldest" or a "second" picked by eye
/// from a list that said otherwise. The same goes for its dates: the earliest and the latest.
/// </summary>
public static class ProtonExtremes
{
    /// <summary>With fewer rows there is nothing to pick from.</summary>
    public const int MinRows = 4;

    private const int MaxFigures = 10;
    private const int MaxDates = 3;
    private const int MostNamed = 3;

    /// <returns>One line a figure ("cost: most Villa Mounir 48,200 USD, then …; least …"); null when there is nothing to rank.</returns>
    public static IReadOnlyList<string>? Of(ProtonDataset dataset)
    {
        // a period that isn't over can't be the least of anything yet
        var rows = dataset.Rows.Where(r => !r.Partial).ToList();
        if (dataset.Compared || rows.Count < MinRows)
        {
            return null;
        }

        var columns = dataset.Columns.Select((column, i) => (Column: column, Index: i)).ToList();
        var names = dataset.Columns[0].Kind;
        var lines = columns.Where(c => c.Column.IsNumber).Take(MaxFigures).Select(c => Figures(c.Column, c.Index, names, rows))
            .Concat(columns.Where(c => c.Column.Kind == ProtonColumnKind.Date).Take(MaxDates)
                .Select(c => Dates(c.Column, c.Index, names, rows)))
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

    private static string? Figures(ProtonColumn column, int index, ProtonColumnKind names, IReadOnlyList<ProtonDataRow> rows)
    {
        var ranked = rows
            .Select(r => (Row: r, Value: r.Cells[index].Number))
            .Where(r => r.Value is not null)
            .OrderByDescending(r => r.Value)
            .Select(r => (Name: Named(r.Row, names), Value: r.Value!.Value))
            .ToList();
        if (ranked.Count < MinRows || ranked[0].Value == ranked[^1].Value)
        {
            return null;
        }

        var most = ranked.TakeWhile((r, i) => i < MostNamed && r.Value > ranked[^1].Value).Select(r => $"{r.Name} {Figure(r.Value, column.Unit)}");
        var least = ranked.Where(r => r.Value == ranked[^1].Value).ToList();
        return $"{column.Key}: most {string.Join(", then ", most)}; least "
            + (least.Count == 1 ? $"{least[0].Name} {Figure(least[0].Value, column.Unit)}" : $"{Figure(least[0].Value, column.Unit)}, shared by {least.Count}");
    }

    private static string? Dates(ProtonColumn column, int index, ProtonColumnKind names, IReadOnlyList<ProtonDataRow> rows)
    {
        var dated = rows.Where(r => r.Cells[index].Date is not null).Select(r => (Row: r, Day: r.Cells[index].Date!.Value)).ToList();
        if (dated.Count < MinRows || dated.Min(r => r.Day) == dated.Max(r => r.Day))
        {
            return null;
        }

        string On(DateOnly day)
        {
            var on = dated.Where(r => r.Day == day).ToList();
            var whose = on.Count > 1 ? $"shared by {on.Count}" : index > 0 ? Named(on[0].Row, names) : on[0].Row.Ref?.Name;
            return whose is null ? Day(day) : $"{Day(day)} {whose}";
        }

        return $"{column.Key}: earliest {On(dated.Min(r => r.Day))}; latest {On(dated.Max(r => r.Day))}";
    }

    /// <summary>A row listed by a number or a day (an invoice, a payment) is told by the record it is about too.</summary>
    private static string Named(ProtonDataRow row, ProtonColumnKind kind)
    {
        var label = Label(row.Cells[0], kind);
        return row.Ref is { Name: { } about } && about != label ? $"{label} ({about})" : label;
    }

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Label(ProtonCell cell, ProtonColumnKind kind) => cell switch
    {
        { Text: { } text } => text,
        { Date: { } month } when kind == ProtonColumnKind.Month => month.ToString("MMM yyyy", CultureInfo.InvariantCulture),
        { Date: { } day } => Day(day),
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
