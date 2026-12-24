using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class CameraSettingRepository : ICameraSettingRepository
{
    private readonly TruckMateDbContext _dbContext;

    public CameraSettingRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyCollection<CameraSetting>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.CameraSettings
            .Where(x => x.IsActive)
            .OrderBy(x => x.CameraOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<CameraSetting>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.CameraSettings
            .OrderBy(x => x.CameraOrder)
            .ToListAsync(cancellationToken);
    }

    public Task<CameraSetting?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return _dbContext.CameraSettings.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task AddAsync(CameraSetting entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.CameraSettings.AddAsync(entity, cancellationToken);
    }

    public Task<int> CountActiveAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.CameraSettings.CountAsync(x => x.IsActive, cancellationToken);
    }
}