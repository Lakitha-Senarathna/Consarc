using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IPrinterSettingRepository
{
    Task<PrinterSetting?> GetAsync(CancellationToken cancellationToken = default);
    Task AddAsync(PrinterSetting entity, CancellationToken cancellationToken = default);
}