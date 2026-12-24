using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Reports;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class WeighTransactionRepository : IWeighTransactionRepository
{
    private readonly TruckMateDbContext _dbContext;

    public WeighTransactionRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(WeighTransaction entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await _dbContext.WeighTransactions.AddAsync(entity, cancellationToken);
    }

    public Task<WeighTransaction?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return Query().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<WeighTransaction?> GetByIdReadOnlyAsync(long id, CancellationToken cancellationToken = default)
    {
        return Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<WeighTransaction?> GetByTransactionNumberAsync(string transactionNumber, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transactionNumber))
            throw new ArgumentException("Transaction number is required.", nameof(transactionNumber));

        var txNo = transactionNumber.Trim();
        return Query().FirstOrDefaultAsync(x => x.TransactionNumber == txNo, cancellationToken);
    }

    public Task<WeighTransaction?> GetPendingByVehicleNumberAsync(string vehicleNumber, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleNumber))
            throw new ArgumentException("Vehicle number is required.", nameof(vehicleNumber));

        var regNo = CanonicalVehicle(vehicleNumber);
        return Query().FirstOrDefaultAsync(
            x => x.VehicleNumber.Replace(" ", "").Replace("-", "").Replace(".", "").Replace("_", "").Replace("/", "") == regNo
                && x.Status == TransactionStatus.Pending,
            cancellationToken);
    }

    /// <summary>
    /// The same plate is often typed in different ways (case, spaces, dashes: "WP CA-1234", "wp-ca-1234", "WPCA1234"). A pending
    /// transaction is looked up by its letters and digits only, so the same truck always finds its own open weighing and can never
    /// be started a second time under another spelling. The stored number itself is not changed.
    /// </summary>
    private static string CanonicalVehicle(string vehicleNumber)
    {
        var letters = new string(vehicleNumber.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return letters.Length == 0 ? vehicleNumber.Trim().ToUpperInvariant() : letters;
    }

    public async Task<IReadOnlyList<WeighTransaction>> GetPendingListByVehicleNumberAsync(
        string vehicleNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleNumber))
            throw new ArgumentException("Vehicle number is required.", nameof(vehicleNumber));

        var regNo = CanonicalVehicle(vehicleNumber);
        return await Query()
            .Where(x => x.VehicleNumber.Replace(" ", "").Replace("-", "").Replace(".", "").Replace("_", "").Replace("/", "") == regNo
                && x.Status == TransactionStatus.Pending)
            .OrderBy(x => x.FirstWeightDateTimeUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<string?> FindActiveTransactionNumberForGatePassAsync(
        string gatePassNumber,
        string? erpRecordNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gatePassNumber))
            return null;

        var gatePass = gatePassNumber.Trim();
        var record = string.IsNullOrWhiteSpace(erpRecordNumber) ? null : erpRecordNumber.Trim();

        // Same Gate Pass and the same ERP record. A record that is not known yet (on either side) cannot be told apart, so
        // it counts as the same. A dispatch Gate Pass with several known ERP records can be weighed once per record.
        return await _dbContext.WeighTransactions
            .AsNoTracking()
            .Where(x => x.GatePassNumber == gatePass
                && x.Status != TransactionStatus.Cancelled
                && (record == null || x.ErpRecordNumber == null || x.ErpRecordNumber == record))
            .Select(x => x.TransactionNumber)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> HasPendingTransactionAsync(string vehicleNumber, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleNumber))
            throw new ArgumentException("Vehicle number is required.", nameof(vehicleNumber));

        var regNo = CanonicalVehicle(vehicleNumber);
        return _dbContext.WeighTransactions.AnyAsync(
            x => x.VehicleNumber.Replace(" ", "").Replace("-", "").Replace(".", "").Replace("_", "").Replace("/", "") == regNo
                && x.Status == TransactionStatus.Pending,
            cancellationToken);
    }

    public async Task<IReadOnlyList<WeighTransaction>> SearchAsync(
        string? vehicleNumber,
        TransactionStatus? status,
        CancellationToken cancellationToken = default,
        int? take = null)
    {
        var query = _dbContext.WeighTransactions
            .AsNoTracking()
            .Include(x => x.BagDetail)
            .Include(x => x.BagLines)
            .Include(x => x.Remarks)
            .Include(x => x.Snapshots)
            .Include(x => x.PdfLogs)
            .AsSplitQuery()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(vehicleNumber))
        {
            var normalized = vehicleNumber.Trim().ToUpperInvariant();
            query = query.Where(x => x.VehicleNumber.Contains(normalized));
        }

        if (status.HasValue)
            query = query.Where(x => x.Status == status.Value);

        var ordered = query.OrderByDescending(x => x.FirstWeightDateTimeUtc);

        // The limit is part of the SQL, so only the newest rows (and their children) are read.
        return take.HasValue
            ? await ordered.Take(take.Value).ToListAsync(cancellationToken)
            : await ordered.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WeighTransaction>> SearchReportAsync(
        TransactionReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        return await BuildReportQuery(filter).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WeighTransaction>> SearchRecentAsync(
        TransactionReportFilter filter,
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take <= 0)
            throw new ArgumentOutOfRangeException(nameof(take));

        // Take() is part of the SQL (TOP n) so only the newest rows and their children are read.
        return await BuildReportQuery(filter)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<TransactionStatusCounts> CountByStatusAsync(
        DateTime fromInclusive,
        DateTime toExclusive,
        CancellationToken cancellationToken = default)
    {
        var grouped = await _dbContext.WeighTransactions
            .AsNoTracking()
            .Where(x => x.FirstWeightDateTimeUtc >= fromInclusive && x.FirstWeightDateTimeUtc < toExclusive)
            .GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        int Count(TransactionStatus status) => grouped.Where(x => x.Status == status).Sum(x => x.Count);

        return new TransactionStatusCounts(
            Count(TransactionStatus.Pending),
            Count(TransactionStatus.Completed),
            Count(TransactionStatus.Cancelled));
    }

    private IQueryable<WeighTransaction> BuildReportQuery(TransactionReportFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var query = _dbContext.WeighTransactions
            .AsNoTracking()
            .Include(x => x.BagDetail)
            .Include(x => x.BagLines)
            .Include(x => x.Remarks)
            .Include(x => x.Snapshots)
            .Include(x => x.PdfLogs)
            .AsSplitQuery()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.VehicleNumber))
        {
            var normalized = filter.VehicleNumber.Trim().ToUpperInvariant();
            query = query.Where(x => x.VehicleNumber.Contains(normalized));
        }

        if (filter.Status.HasValue)
            query = query.Where(x => x.Status == filter.Status.Value);

        if (filter.FromDateUtc.HasValue)
            query = query.Where(x => x.FirstWeightDateTimeUtc >= filter.FromDateUtc.Value.Date);

        if (filter.ToDateUtc.HasValue)
        {
            var to = filter.ToDateUtc.Value.Date.AddDays(1).AddTicks(-1);
            query = query.Where(x => x.FirstWeightDateTimeUtc <= to);
        }

        if (filter.SupplierId.HasValue)
            query = query.Where(x => x.SupplierId == filter.SupplierId.Value);

        if (filter.MaterialId.HasValue)
            query = query.Where(x => x.MaterialId == filter.MaterialId.Value);

        if (filter.TransporterId.HasValue)
            query = query.Where(x => x.TransporterId == filter.TransporterId.Value);

        if (filter.OperatorId.HasValue)
            query = query.Where(x => x.OperatorId == filter.OperatorId.Value);

        if (filter.DirectionType.HasValue)
            query = query.Where(x => x.DirectionType == filter.DirectionType.Value);

        if (filter.DirectionOptionId.HasValue)
            query = query.Where(x => x.DirectionOptionId == filter.DirectionOptionId.Value);

        //aPPLY RE PRINT FILTER
        if (!string.IsNullOrWhiteSpace(filter.TransactionNumber))
        {
            var ticket = filter.TransactionNumber.Trim();
            query = query.Where(x => x.TransactionNumber.Contains(ticket));
        }

        if (!string.IsNullOrWhiteSpace(filter.JobNo))
        {
            var jobNo = DimoJobNumberHelper.NormalizeFilter(filter.JobNo);

            query = query.Where(x =>
                x.JobNo != null &&
                x.JobNo.Contains(jobNo));
        }

        query = filter.ReportType switch
        {
            TransactionReportType.PendingOnly => query.Where(x => x.Status == TransactionStatus.Pending),
            TransactionReportType.CompletedOnly => query.Where(x => x.Status == TransactionStatus.Completed),
            TransactionReportType.CancelledOnly => query.Where(x => x.Status == TransactionStatus.Cancelled),
            TransactionReportType.GoodsReceiptOnly => query.Where(x => x.DirectionType == DirectionType.GR),
            TransactionReportType.GoodsDispatchOnly => query.Where(x => x.DirectionType == DirectionType.GD),
            _ => query
        };

        return query.OrderByDescending(x => x.FirstWeightDateTimeUtc);
    }

    public async Task<string?> GetLastTransactionNumberForYearAsync(
        int year,
        CancellationToken cancellationToken = default)
    {
        var prefix = $"{year % 100:D2}-";

        return await _dbContext.WeighTransactions
            .Where(x => x.TransactionNumber.StartsWith(prefix))
            .OrderByDescending(x => x.TransactionNumber)
            .Select(x => x.TransactionNumber)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private IQueryable<WeighTransaction> Query()
    {
        return _dbContext.WeighTransactions
            .Include(x => x.BagDetail)
            .Include(x => x.BagLines)
            .Include(x => x.Remarks)
            .Include(x => x.Snapshots)
            .Include(x => x.PdfLogs)
            .AsSplitQuery();
    }
}
