namespace TruckMate.Application.DTOs.Transactions;

/// <summary>
/// A transaction whose First Weight is saved and whose Second Weight is not yet: the LOCAL business state
/// "Pending Second Weight". The ERP delivery state of its weights is a different thing, shown separately as
/// <see cref="ErpSyncState"/> ("ERP Sync Pending", "ERP Synced", ...), taken from the sync queue, never from this status.
/// </summary>
public sealed class PendingTransactionListItemDto
{
    /// <summary>Local business status of every row in this list.</summary>
    public const string PendingSecondWeightLabel = "Pending Second Weight";

    public long Id { get; init; }
    public string TransactionNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public string? PurchaseOrderNumber { get; init; }
    public int? BagCount { get; init; }
    public decimal FirstWeight { get; init; }
    public DateTime FirstWeightDateTimeUtc { get; init; }
    public string? FirstWeightRemark { get; init; }

    public string? GatePassNumber { get; init; }
    public string? ErpFlow { get; init; }
    public string? ErpRecordNumber { get; init; }

    /// <summary>"-" when the transaction has no Gate Pass (not sent to the ERP).</summary>
    public string ErpSyncState { get; init; } = ErpSyncStateText.NotApplicable;

    public string LocalStatus => PendingSecondWeightLabel;
    public string GatePassDisplay => string.IsNullOrWhiteSpace(GatePassNumber) ? "-" : GatePassNumber;
}

/// <summary>Operator-facing wording of the ERP delivery state (separate from the local transaction status).</summary>
public static class ErpSyncStateText
{
    public const string NotApplicable = "-";
    public const string Pending = "ERP Sync Pending";
    public const string Synced = "ERP Synced";
    public const string NeedsReview = "ERP Needs Review";
    public const string Failed = "ERP Sync Failed";

    public static string For(TruckMate.Domain.Enums.ErpSyncStatus? status) => status switch
    {
        null => NotApplicable,
        TruckMate.Domain.Enums.ErpSyncStatus.Succeeded => Synced,
        TruckMate.Domain.Enums.ErpSyncStatus.NeedsReview => NeedsReview,
        TruckMate.Domain.Enums.ErpSyncStatus.PermanentlyFailed => Failed,
        TruckMate.Domain.Enums.ErpSyncStatus.Cancelled => Failed,
        _ => Pending
    };
}
