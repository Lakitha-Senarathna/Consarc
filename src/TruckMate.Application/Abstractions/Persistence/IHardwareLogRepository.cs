using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IHardwareLogRepository
{
    Task AddAsync(HardwareLog entity, CancellationToken cancellationToken = default);
    Task<int> CountRecentFaultsAsync(DateTime sinceUtc, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<HardwareLog>> GetRecentAsync(int count, CancellationToken cancellationToken = default);
}
