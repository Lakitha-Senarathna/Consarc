using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IAuditTrailRepository
{
    Task AddAsync(AuditTrail entity, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<AuditTrail>> SearchAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        int? userId,
        string? actionType,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<AuditTrail>> GetRecentAsync(int count, CancellationToken cancellationToken = default);
}