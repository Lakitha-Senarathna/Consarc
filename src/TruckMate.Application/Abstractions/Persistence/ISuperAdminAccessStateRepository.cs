using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ISuperAdminAccessStateRepository
{
    Task<SuperAdminAccessState?> GetAsync(CancellationToken cancellationToken = default);
    Task AddAsync(SuperAdminAccessState entity, CancellationToken cancellationToken = default);
}