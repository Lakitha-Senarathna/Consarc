using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ISystemLicenseRepository
{
    Task<SystemLicense?> GetAsync(CancellationToken cancellationToken = default);
    Task AddAsync(SystemLicense entity, CancellationToken cancellationToken = default);
}