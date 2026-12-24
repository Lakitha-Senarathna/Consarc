using Microsoft.Data.SqlClient;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Infrastructure.System;

namespace TruckMate.Infrastructure.Persistence;

public sealed class SqlServerDatabaseBackupService : IDatabaseBackupService
{
    private const string BackupName = "TruckMate pre-migration backup";

    public async Task<DatabaseBackupResult> BackupBeforeMigrationAsync(
        string? connectionString,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Database backup failed because the connection string is missing.");

        Directory.CreateDirectory(TruckMateRuntimePaths.DatabaseBackupDirectory);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var databaseName = connection.Database;
        if (string.IsNullOrWhiteSpace(databaseName))
            throw new InvalidOperationException("Database backup failed because the database name could not be resolved.");

        var safeDatabaseName = SanitizeFileName(databaseName);
        var backupPath = Path.Combine(
            TruckMateRuntimePaths.DatabaseBackupDirectory,
            $"{safeDatabaseName}_PreMigration_{DateTime.UtcNow:yyyyMMdd_HHmmss}.bak");

        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText = $"""
            BACKUP DATABASE {QuoteIdentifier(databaseName)}
            TO DISK = @BackupPath
            WITH INIT, COPY_ONLY, NAME = @BackupName
        """;
        command.Parameters.AddWithValue("@BackupPath", backupPath);
        command.Parameters.AddWithValue("@BackupName", BackupName);

        await command.ExecuteNonQueryAsync(cancellationToken);

        return new DatabaseBackupResult(
            BackupCreated: true,
            BackupPath: backupPath,
            Message: $"Database backup created before migration: {backupPath}");
    }

    private static string QuoteIdentifier(string value)
    {
        return "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        return new string(chars).Trim();
    }
}
