using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IIndicatorSettingRepository
{
    Task<IndicatorSetting?> GetCurrentAsync(CancellationToken cancellationToken = default);
    Task<IndicatorSetting?> GetActiveAsync(CancellationToken cancellationToken = default);
    Task<IndicatorSetting?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task AddAsync(IndicatorSetting setting, CancellationToken cancellationToken = default);
    Task SaveAsync(IndicatorSetting setting, CancellationToken cancellationToken = default);
}
