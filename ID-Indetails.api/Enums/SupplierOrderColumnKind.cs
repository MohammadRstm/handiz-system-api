namespace ID_Indetails.api.Enums;

/// <summary>What a supplier order's column holds. Quantity, unit price and amount are on every order; the rest are free.</summary>
public enum SupplierOrderColumnKind
{
    /// <summary>Free words, such as a product code or a description.</summary>
    Text,
    /// <summary>A free number, such as a box count.</summary>
    Number,
    Quantity,
    UnitPrice,
    /// <summary>A discount on the row, in percent. Optional, at most one.</summary>
    Discount,
    Amount,
}
