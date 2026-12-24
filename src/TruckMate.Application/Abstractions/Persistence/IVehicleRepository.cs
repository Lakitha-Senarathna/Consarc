using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IVehicleRepository
{
    Task<Vehicle?> GetByRegistrationNumberAsync(string registrationNumber, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Vehicle>> GetActiveAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Vehicle entity, CancellationToken cancellationToken = default);
}