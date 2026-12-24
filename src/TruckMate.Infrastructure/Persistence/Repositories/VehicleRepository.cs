using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class VehicleRepository : IVehicleRepository
{
    private readonly TruckMateDbContext _dbContext;

    public VehicleRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Vehicle?> GetByRegistrationNumberAsync(string registrationNumber, CancellationToken cancellationToken = default)
    {
        var regNo = registrationNumber.Trim().ToUpperInvariant();
        return _dbContext.Vehicles.FirstOrDefaultAsync(x => x.RegistrationNumber == regNo, cancellationToken);
    }

    public async Task<IReadOnlyCollection<Vehicle>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.Vehicles
            .Where(x => x.IsActive)
            .OrderBy(x => x.RegistrationNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Vehicle entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.Vehicles.AddAsync(entity, cancellationToken);
    }
}