namespace TruckMate.Application.Abstractions.Persistence;

public interface IDatabaseBackupService
{
    Task<DatabaseBackupResult> BackupBeforeMigrationAsync(
        string? connectionString,
        string reason,
        CancellationToken cancellationToken = default);
}

public sealed record DatabaseBackupResult(
    bool BackupCreated,
    string? BackupPath,
    string Message);
