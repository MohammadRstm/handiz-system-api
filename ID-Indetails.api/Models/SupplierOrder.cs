namespace ID_Indetails.api.Models;

/// <summary>
/// An order the company sends to a supplier, drafted by an Execution employee and kept under an Execution project. It is
/// a paper only: nothing in it touches the project's money. Its header fields, columns and rows are free, so they are
/// kept together as one JSON document (<see cref="Content"/>); the fields searched and listed are columns of their own.
/// </summary>
public class SupplierOrder
{
    public long Id { get; set; }

    public long ProjectId { get; set; }

    /// <summary>PO-YYYY-NNN, one sequence a year for the whole company.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>Who the order is for, when the writer names them; empty when they don't (it is optional).</summary>
    public string SupplierName { get; set; } = string.Empty;

    /// <summary>USD or LBP.</summary>
    public string Currency { get; set; } = string.Empty;

    public DateOnly OrderDate { get; set; }

    /// <summary>The grand total in <see cref="Currency"/>, worked out from the rows on every save.</summary>
    public decimal Total { get; set; }

    /// <summary>The header fields, columns, rows, tax and discount (<c>SupplierOrderContent</c>), as JSON.</summary>
    public string Content { get; set; } = "{}";

    public long CreatedById { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public Project Project { get; set; } = null!;

    public User CreatedBy { get; set; } = null!;
}
