using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.SuperAdmin;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Files;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.System;

public sealed class OperationalHealthProbe : IOperationalHealthProbe
{
    private readonly IDbContextFactory<TruckMateDbContext> _dbContextFactory;
    private readonly IPrinterDiscoveryService _printerDiscoveryService;
    private readonly FileStorageOptions _fileStorageOptions;
    private readonly IWorkerHealthRegistry _workerHealthRegistry;

    public OperationalHealthProbe(
        IDbContextFactory<TruckMateDbContext> dbContextFactory,
        IPrinterDiscoveryService printerDiscoveryService,
        IOptions<FileStorageOptions> fileStorageOptions,
        IWorkerHealthRegistry workerHealthRegistry)
    {
        _dbContextFactory = dbContextFactory;
        _printerDiscoveryService = printerDiscoveryService;
        _fileStorageOptions = fileStorageOptions.Value;
        _workerHealthRegistry = workerHealthRegistry;
    }

    public async Task<OperationalHealthCheckDto> CheckDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var checkedAt = DateTime.UtcNow;

        try
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);
            return new OperationalHealthCheckDto
            {
                Name = "Database",
                Status = canConnect ? OperationalHealthStatus.Healthy : OperationalHealthStatus.Critical,
                Message = canConnect ? "Database connection is available." : "Database connection failed.",
                CheckedAtUtc = checkedAt
            };
        }
        catch (Exception ex)
        {
            return Critical("Database", ex.Message, checkedAt);
        }
    }

    public async Task<OperationalHealthCheckDto> CheckErpQueueConsistencyAsync(CancellationToken cancellationToken = default)
    {
        var checkedAt = DateTime.UtcNow;

        try
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var activeProfiles = await dbContext.ErpIntegrationProfiles
                .AsNoTracking()
                .CountAsync(x => x.IsActive, cancellationToken);
            var activeBags = await dbContext.Bags
                .AsNoTracking()
                .CountAsync(x => x.IsActive, cancellationToken);
            var duplicateSupplierCodes = await dbContext.Suppliers
                .AsNoTracking()
                .Where(x => x.NormalizedCode != string.Empty)
                .GroupBy(x => x.NormalizedCode)
                .Where(x => x.Count() > 1)
                .CountAsync(cancellationToken);
            var duplicateMaterialCodes = await dbContext.Materials
                .AsNoTracking()
                .Where(x => x.NormalizedCode != string.Empty)
                .GroupBy(x => x.NormalizedCode)
                .Where(x => x.Count() > 1)
                .CountAsync(cancellationToken);
            var duplicateQueueItems = await dbContext.ErpSyncOutbox
                .AsNoTracking()
                .GroupBy(x => new { x.WeighTransactionId, x.ErpIntegrationProfileId, x.OperationType })
                .Where(x => x.Count() > 1)
                .CountAsync(cancellationToken);
            var invalidQueueItems = await dbContext.ErpSyncOutbox
                .AsNoTracking()
                .CountAsync(x =>
                    (x.Status == ErpSyncStatus.Processing && x.ProcessingStartedAtUtc == null) ||
                    (x.Status == ErpSyncStatus.Succeeded && x.CompletedAtUtc == null) ||
                    ((x.Status == ErpSyncStatus.Pending || x.Status == ErpSyncStatus.Failed) &&
                        x.AttemptCount >= x.MaxRetryCount + 1),
                    cancellationToken);

            var issues = new List<string>();
            if (activeProfiles > 1)
                issues.Add($"{activeProfiles} active ERP profiles");
            if (activeBags > 1)
                issues.Add($"{activeBags} active bags");
            if (duplicateSupplierCodes > 0)
                issues.Add($"{duplicateSupplierCodes} duplicate supplier code groups");
            if (duplicateMaterialCodes > 0)
                issues.Add($"{duplicateMaterialCodes} duplicate material code groups");
            if (duplicateQueueItems > 0)
                issues.Add($"{duplicateQueueItems} duplicate ERP queue groups");
            if (invalidQueueItems > 0)
                issues.Add($"{invalidQueueItems} inconsistent ERP queue items");

            return new OperationalHealthCheckDto
            {
                Name = "ERP/Data Consistency",
                Status = issues.Count == 0 ? OperationalHealthStatus.Healthy : OperationalHealthStatus.Critical,
                Message = issues.Count == 0
                    ? "ERP profile, bag, master-data, and ERP queue consistency checks passed."
                    : string.Join("; ", issues) + ".",
                CheckedAtUtc = checkedAt
            };
        }
        catch (Exception ex)
        {
            return Critical("ERP/Data Consistency", ex.Message, checkedAt);
        }
    }

    public Task<OperationalHealthCheckDto> CheckPrinterAccessAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var checkedAt = DateTime.UtcNow;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var printers = _printerDiscoveryService.GetInstalledPrinters();
                var defaultPrinter = _printerDiscoveryService.GetDefaultPrinterName();
                var status = printers.Count > 0 ? OperationalHealthStatus.Healthy : OperationalHealthStatus.Warning;
                var message = printers.Count > 0
                    ? $"{printers.Count} printer(s) available. Default: {defaultPrinter ?? "none"}."
                    : "No installed printers were detected.";

                return new OperationalHealthCheckDto
                {
                    Name = "Printer Access",
                    Status = status,
                    Message = message,
                    CheckedAtUtc = checkedAt
                };
            }
            catch (Exception ex)
            {
                return Critical("Printer Access", ex.Message, checkedAt);
            }
        }, cancellationToken);
    }

    public async Task<OperationalHealthCheckDto> CheckPdfStoragePathAsync(CancellationToken cancellationToken = default)
    {
        var checkedAt = DateTime.UtcNow;

        try
        {
            var basePath = _fileStorageOptions.BasePath;
            if (string.IsNullOrWhiteSpace(basePath))
                return Critical("PDF Storage", "FileStorage:BasePath is missing.", checkedAt);

            Directory.CreateDirectory(basePath);
            var probePath = Path.Combine(basePath, $".truckmate-health-{Guid.NewGuid():N}.tmp");
            await File.WriteAllTextAsync(probePath, "ok", cancellationToken);
            File.Delete(probePath);

            return new OperationalHealthCheckDto
            {
                Name = "PDF Storage",
                Status = OperationalHealthStatus.Healthy,
                Message = $"Storage path is writable: {basePath}",
                CheckedAtUtc = checkedAt
            };
        }
        catch (Exception ex)
        {
            return Critical("PDF Storage", ex.Message, checkedAt);
        }
    }

    public Task<OperationalHealthCheckDto> CheckWorkerHealthAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var checkedAt = DateTime.UtcNow;
        var snapshots = _workerHealthRegistry.GetSnapshots(checkedAt);
        if (snapshots.Count == 0)
        {
            return Task.FromResult(new OperationalHealthCheckDto
            {
                Name = "Background Workers",
                Status = OperationalHealthStatus.Warning,
                Message = "No background worker heartbeat has been recorded yet.",
                CheckedAtUtc = checkedAt
            });
        }

        var recentErrors = snapshots.Count(x => x.HasRecentError);
        var staleWorkers = snapshots.Count(x => !x.HasRecentHeartbeat);
        var status = recentErrors > 0
            ? OperationalHealthStatus.Critical
            : staleWorkers > 0
                ? OperationalHealthStatus.Warning
                : OperationalHealthStatus.Healthy;

        var message = status switch
        {
            OperationalHealthStatus.Healthy => $"{snapshots.Count} background worker(s) reporting recent heartbeat.",
            OperationalHealthStatus.Warning => $"{staleWorkers} background worker(s) have stale heartbeat.",
            _ => $"{recentErrors} background worker(s) reported recent errors."
        };

        return Task.FromResult(new OperationalHealthCheckDto
        {
            Name = "Background Workers",
            Status = status,
            Message = message,
            CheckedAtUtc = checkedAt
        });
    }


    public Task<FallbackLogStatusDto> GetFallbackLogStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var directory = GetFallbackLogDirectory();
        if (!Directory.Exists(directory))
        {
            return Task.FromResult(new FallbackLogStatusDto
            {
                DirectoryPath = directory
            });
        }

        var files = Directory
            .EnumerateFiles(directory, "system-errors-*.log")
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ToArray();

        return Task.FromResult(new FallbackLogStatusDto
        {
            IsActive = files.Length > 0,
            FileCount = files.Length,
            LatestWriteUtc = files.FirstOrDefault()?.LastWriteTimeUtc,
            DirectoryPath = directory,
            RecentFiles = files.Take(5).Select(x => x.FullName).ToList()
        });
    }

    public async Task<IReadOnlyCollection<string>> ImportFallbackLogsAsync(int maxFiles, CancellationToken cancellationToken = default)
    {
        var directory = GetFallbackLogDirectory();
        if (!Directory.Exists(directory))
            return Array.Empty<string>();

        var files = Directory
            .EnumerateFiles(directory, "system-errors-*.log")
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Take(Math.Max(1, maxFiles))
            .ToArray();

        var imported = new List<string>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var content = await File.ReadAllTextAsync(file.FullName, cancellationToken);
            imported.Add($"{file.Name}{Environment.NewLine}{Trim(content, 3500)}");
        }

        return imported;
    }

    private static OperationalHealthCheckDto Critical(string name, string message, DateTime checkedAt)
    {
        return new OperationalHealthCheckDto
        {
            Name = name,
            Status = OperationalHealthStatus.Critical,
            Message = message,
            CheckedAtUtc = checkedAt
        };
    }

    private static string GetFallbackLogDirectory()
    {
        return TruckMateRuntimePaths.LogDirectory;
    }

    private static string Trim(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
