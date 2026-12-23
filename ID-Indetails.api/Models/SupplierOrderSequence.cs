namespace ID_Indetails.api.Models;

/// <summary>
/// The last supplier order number used in a calendar year, for the whole company. Taken under a row lock so two
/// people never get the same number.
/// </summary>
public class SupplierOrderSequence
{
    public int Year { get; set; }

    public int LastNumber { get; set; }
}
