using TruckMate.Application.DTOs.Reports;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IWeighTransactionRepository
{
    Task AddAsync(WeighTransaction entity, CancellationToken cancellationToken = default);
    Task<WeighTransaction?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<WeighTransaction?> GetByIdReadOnlyAsync(long id, CancellationToken cancellationToken = default);
    Task<WeighTransaction?> GetByTransactionNumberAsync(string transactionNumber, CancellationToken cancellationToken = default);
    Task<WeighTransaction?> GetPendingByVehicleNumberAsync(string vehicleNumber, CancellationToken cancellationToken = default);

    /// <summary>Every Pending (second weight not yet saved) transaction of the vehicle, oldest first. Normally zero or one.</summary>
    Task<IReadOnlyList<WeighTransaction>> GetPendingListByVehicleNumberAsync(string vehicleNumber, CancellationToken cancellationToken = default);
    Task<bool> HasPendingTransactionAsync(string vehicleNumber, CancellationToken cancellationToken = default);

    /// <summary>
    /// The transaction number of a Pending or Completed (not Cancelled) transaction that already uses this Gate Pass (and,
    /// when given, this ERP record); null when it is free. Used to stop a Gate Pass being weighed twice.
    /// </summary>
    Task<string?> FindActiveTransactionNumberForGatePassAsync(
        string gatePassNumber,
        string? erpRecordNumber,
        CancellationToken cancellationToken = default);
    /// <param name="take">Optional row limit applied by the database query (newest first) before child collections are loaded.</param>
    Task<IReadOnlyList<WeighTransaction>> SearchAsync(string? vehicleNumber, TransactionStatus? status, CancellationToken cancellationToken = default, int? take = null);
    Task<IReadOnlyList<WeighTransaction>> SearchReportAsync(TransactionReportFilter filter, CancellationToken cancellationToken = default);

    /// <summary>
    /// Same filters as <see cref="SearchReportAsync"/>, no tracking, newest first, with the row limit applied by the
    /// database query (before the child collections are loaded) instead of after materializing everything.
    /// </summary>
    Task<IReadOnlyList<WeighTransaction>> SearchRecentAsync(TransactionReportFilter filter, int take, CancellationToken cancellationToken = default);

    /// <summary>Counts by status for transactions whose first weight is within [fromInclusive, toExclusive); aggregate SQL only.</summary>
    Task<TransactionStatusCounts> CountByStatusAsync(DateTime fromInclusive, DateTime toExclusive, CancellationToken cancellationToken = default);
    Task<string?> GetLastTransactionNumberForYearAsync(int year, CancellationToken cancellationToken = default);
}
