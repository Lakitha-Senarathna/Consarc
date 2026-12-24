using TruckMate.Application.DTOs.SuperAdmin;

namespace TruckMate.Application.Abstractions.System;

public interface IOperationalHealthProbe
{
    Task<OperationalHealthCheckDto> CheckDatabaseAsync(CancellationToken cancellationToken = default);
    Task<OperationalHealthCheckDto> CheckErpQueueConsistencyAsync(CancellationToken cancellationToken = default);
    Task<OperationalHealthCheckDto> CheckPrinterAccessAsync(CancellationToken cancellationToken = default);
    Task<OperationalHealthCheckDto> CheckPdfStoragePathAsync(CancellationToken cancellationToken = default);
    Task<OperationalHealthCheckDto> CheckWorkerHealthAsync(CancellationToken cancellationToken = default);
    Task<FallbackLogStatusDto> GetFallbackLogStatusAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<string>> ImportFallbackLogsAsync(int maxFiles, CancellationToken cancellationToken = default);
}
