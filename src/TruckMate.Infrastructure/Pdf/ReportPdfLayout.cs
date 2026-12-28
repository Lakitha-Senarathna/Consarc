namespace TruckMate.Infrastructure.Pdf;

/// <summary>
/// Column plan for the transaction report PDF (A4 landscape, 20pt margins: 801.89pt usable width).
/// Numeric columns are sized from the widest values the business produces (for example 125,000.000 kg)
/// so a number never wraps mid-value; the two relative columns (Supplier, Material) absorb the rest.
/// </summary>
public static class ReportPdfLayout
{
    public const float FontSize = 7f;
    public const float CellHorizontalPadding = 4f;

    public const float No = 20f;
    public const float Ticket = 48f;
    public const float Date = 46f;
    public const float Vehicle = 48f;
    public const float Snapshot = 34f;
    public const float PurchaseOrder = 44f;
    public const float Direction = 27f;
    public const float Type = 31f;
    public const float FirstWeight = 38f;
    public const float SecondWeight = 38f;
    public const float Bags = 30f;
    public const float BagUnit = 40f;
    public const float BagDeduction = 48f;
    public const float ScaleNet = 42f;
    public const float QualityDeduction = 48f;
    public const float FinalNet = 52f;
    public const float Status = 40f;

    /// <summary>Printable width of an A4 landscape page with 20pt margins.</summary>
    public const float UsableWidth = 841.89f - 40f;

    public static float FixedColumnsTotal =>
        No + Ticket + Date + Vehicle + Snapshot + PurchaseOrder + Direction + Type + FirstWeight + SecondWeight +
        Bags + BagUnit + BagDeduction + ScaleNet + QualityDeduction + FinalNet + Status;

    /// <summary>
    /// Width a numeric cell needs at <see cref="FontSize"/>, using Arial advance widths
    /// (digits 0.556 em, '.' and ',' 0.278 em, '-' 0.333 em) plus both horizontal paddings.
    /// </summary>
    public static float RequiredNumericCellWidth(string text)
    {
        var em = 0f;
        foreach (var ch in text)
        {
            em += ch switch
            {
                '.' or ',' => 0.278f,
                '-' => 0.333f,
                ' ' => 0.278f,
                _ => 0.556f
            };
        }

        return em * FontSize + (2 * CellHorizontalPadding);
    }
}
