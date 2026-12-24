namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>
/// A transaction still needs a supplier and a material reference. ERP partner and material names are NOT turned into master
/// records: they are kept on the transaction (snapshot) and an unknown name points at these two fixed placeholder rows.
/// </summary>
public static class GatePassPlaceholders
{
    public const string Code = "ERP-GATE-PASS";
    public const string SupplierName = "ERP Gate Pass partner (name on transaction)";
    public const string MaterialName = "ERP Gate Pass material (name on transaction)";
}
