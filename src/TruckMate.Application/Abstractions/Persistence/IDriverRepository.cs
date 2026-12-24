using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IDriverRepository
{
    Task<Driver?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Driver>> GetActiveAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Driver entity, CancellationToken cancellationToken = default);
}