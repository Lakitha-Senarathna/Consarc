using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IErpIntegrationProfileRepository
{
    Task<IReadOnlyList<ErpIntegrationProfile>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ErpIntegrationProfile?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<ErpIntegrationProfile?> GetActiveAsync(CancellationToken cancellationToken = default);
    Task AddAsync(ErpIntegrationProfile entity, CancellationToken cancellationToken = default);
}
