namespace TruckMate.Domain.Enums;

public enum ErpSyncStatus
{
    Pending = 1,
    Processing = 2,
    Succeeded = 3,
    Failed = 4,
    PermanentlyFailed = 5,
    Cancelled = 6,

    /// <summary>
    /// Gate Pass sync only: the ERP answered in a way a person must look at (business-state conflict, an existing ERP record
    /// found while reconciling, or a response without the record reference). Never retried automatically.
    /// </summary>
    NeedsReview = 7
}
