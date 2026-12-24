using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class PdfGenerationJobRepository : IPdfGenerationJobRepository
{
    private static readonly TimeSpan InProgressLease = TimeSpan.FromMinutes(5);
    private readonly TruckMateDbContext _dbContext;

    public PdfGenerationJobRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(PdfGenerationJob entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await _dbContext.PdfGenerationJobs.AddAsync(entity, cancellationToken);
    }

    public Task<PdfGenerationJob?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.PdfGenerationJobs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<PdfGenerationJob?> GetActiveAsync(
        long weighTransactionId,
        PdfVersionType versionType,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.PdfGenerationJobs.FirstOrDefaultAsync(
            x => x.WeighTransactionId == weighTransactionId
                && x.VersionType == versionType
                && (x.Status == OutputJobStatus.Pending || x.Status == OutputJobStatus.InProgress),
            cancellationToken);
    }

    public Task<PdfGenerationJob?> GetNextPendingAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var staleLockBefore = utcNow.Subtract(InProgressLease);

        return _dbContext.PdfGenerationJobs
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
        return _dbContext.PdfGenerationJobs.CountAsync(x => x.Status == status, cancellationToken);
    }

    public async Task<IReadOnlyCollection<PdfGenerationJob>> GetRecentFailuresAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.PdfGenerationJobs
            .AsNoTracking()
            .Where(x => x.Status == OutputJobStatus.Failed)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public Task<PdfGenerationJob?> GetLatestByStatusAsync(OutputJobStatus status, CancellationToken cancellationToken = default)
    {
        return _dbContext.PdfGenerationJobs
            .AsNoTracking()
            .Where(x => x.Status == status)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
