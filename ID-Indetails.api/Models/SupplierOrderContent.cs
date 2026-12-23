using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// The free part of a supplier order, kept as the JSON of <see cref="SupplierOrder.Content"/>: the header's fields, the
/// table's columns in order and its rows, and the tax and discount on the whole order.
/// </summary>
public sealed record SupplierOrderContent
{
    public IReadOnlyList<SupplierOrderField> Fields { get; init; } = [];

    public IReadOnlyList<SupplierOrderColumn> Columns { get; init; } = [];

    public IReadOnlyList<SupplierOrderRow> Rows { get; init; } = [];

    /// <summary>Tax on the whole order, as an amount in the order's currency.</summary>
    public decimal Tax { get; init; }

    /// <summary>A discount on the whole order, as an amount in the order's currency.</summary>
    public decimal Discount { get; init; }

    public string? Note { get; init; }
}

/// <summary>A labelled value in the header, such as the supplier's phone. Either label may be left empty, not both.</summary>
public sealed record SupplierOrderField(string? LabelAr, string? LabelEn, string? Value, TextDirection Direction = TextDirection.Auto);

/// <param name="Id">The client's own key for the column, which rows use for their cells.</param>
/// <param name="Width">How wide it is against the others, from 0.5 to 12, to two decimals: a column dragged wider moves smoothly.</param>
public sealed record SupplierOrderColumn(
    string Id, SupplierOrderColumnKind Kind, string? LabelAr, string? LabelEn, TextDirection Direction = TextDirection.Auto, decimal Width = 1);

/// <summary>
/// One row. The quantity, unit price, discount and amount are typed; the free columns' values are in
/// <see cref="Cells"/>, by column id. The amount is worked out when the quantity and unit price are both given.
/// </summary>
public sealed record SupplierOrderRow
{
    public decimal? Quantity { get; init; }

    public decimal? UnitPrice { get; init; }

    /// <summary>In percent, 0 to 100.</summary>
    public decimal? Discount { get; init; }

    public decimal? Amount { get; init; }

    public IReadOnlyDictionary<string, string?> Cells { get; init; } = new Dictionary<string, string?>();
}
