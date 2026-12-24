using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IPermissionRepository
{
    Task<IReadOnlyCollection<Permission>> GetAllAsync(CancellationToken cancellationToken = default);
}