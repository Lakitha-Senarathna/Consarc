namespace TruckMate.Application.Abstractions.Persistence;

public enum DatabaseFailureKind
{
    Unknown,
    DuplicateTransactionNumber,
    DuplicatePendingVehicle,
    DuplicateTransactionCounterYear,
    DuplicateSupplierName,
    DuplicateMaterialName,
    DuplicateMaterialCode,
    ConcurrencyConflict
}
