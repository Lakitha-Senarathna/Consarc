namespace TruckMate.Application.DTOs.Reports;

/// <summary>Per-status transaction counts produced by an aggregate (GROUP BY) query, never by loading rows.</summary>
public sealed record TransactionStatusCounts(int Pending, int Completed, int Cancelled)
{
    public int Total => Pending + Completed + Cancelled;
}
