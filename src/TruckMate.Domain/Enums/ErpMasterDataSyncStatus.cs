namespace TruckMate.Domain.Enums;

public enum ErpMasterDataSyncStatus
{
    Started = 1,
    Previewed = 2,
    Completed = 3,
    CompletedWithWarnings = 4,
    Failed = 5,
    Cancelled = 6
}
