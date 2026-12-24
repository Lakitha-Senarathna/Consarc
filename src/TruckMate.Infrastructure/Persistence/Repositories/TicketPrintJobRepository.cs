using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class TicketPrintJobRepository : ITicketPrintJobRepository
{
    private static readonly TimeSpan InProgressLease = TimeSpan.FromMinutes(5);
    private readonly TruckMateDbContext _dbContext;

    public TicketPrintJobRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(TicketPrintJob entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await _dbContext.TicketPrintJobs.AddAsync(entity, cancellationToken);
    }

    public Task<TicketPrintJob?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.TicketPrintJobs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<TicketPrintJob?> GetActiveAsync(
        long weighTransactionId,
        TicketPrintLayout layout,
        TicketPrintJobSource source,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.TicketPrintJobs.FirstOrDefaultAsync(
            x => x.WeighTransactionId == weighTransactionId
                && x.Layout == layout
                && x.Source == source
                && (x.Status == OutputJobStatus.Pending || x.Status == OutputJobStatus.InProgress),
            cancellationToken);
    }

    public Task<TicketPrintJob?> GetNextPendingAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var staleLockBefore = utcNow.Subtract(InProgressLease);

        return _dbContext.TicketPrintJobs
            .Where(x =>
                (x.Status == OutputJobStatus.Pending
                    && (x.NextAttemptAtUtc == null || x.NextAttemptAtUtc <= utcNow))
                || (x.Status == OutputJobStatus.InProgress
                    && x.LockedAtUtc != null
                    && x.LockedAtUtc <= staleLockBefore))
            .OrderBy(x => x.CreatedAtJobUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<int> CountByStatusAsync(OutputJobStatus status, CancellationToken cancellationToken = default)
    {
        return _dbContext.TicketPrintJobs.CountAsync(x => x.Status == status, cancellationToken);
    }

    public async Task<IReadOnlyCollection<TicketPrintJob>> GetRecentFailuresAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.TicketPrintJobs
            .AsNoTracking()
            .Where(x => x.Status == OutputJobStatus.Failed)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public Task<TicketPrintJob?> GetLatestByStatusAsync(OutputJobStatus status, CancellationToken cancellationToken = default)
    {
        return _dbContext.TicketPrintJobs
            .AsNoTracking()
            .Where(x => x.Status == status)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
