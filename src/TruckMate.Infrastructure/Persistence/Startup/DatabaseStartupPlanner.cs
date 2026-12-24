namespace TruckMate.Infrastructure.Persistence.Startup;

public enum DatabaseStartupAction
{
    /// <summary>The database does not exist: EF Core migrations create it and the whole schema. No backup.</summary>
    CreateDatabaseWithMigrations = 1,

    /// <summary>The database exists with pending migrations: take the safety backup first, then migrate.</summary>
    BackupThenMigrate = 2,

    /// <summary>The database exists and is already at the latest migration: just start.</summary>
    NoMigrationNeeded = 3
}

public sealed record DatabaseStartupPlan(DatabaseStartupAction Action, bool RequiresBackup, bool ApplyMigrations);

/// <summary>
/// The decision table for the first-run / upgrade startup, kept free of SQL Server so it can be unit tested.
/// There is never a backup of a database that does not exist yet, and the schema is always built by migrations.
/// </summary>
public static class DatabaseStartupPlanner
{
    public static DatabaseStartupPlan Plan(bool databaseExists, int pendingMigrationCount)
    {
        if (pendingMigrationCount < 0)
            throw new ArgumentOutOfRangeException(nameof(pendingMigrationCount));

        if (!databaseExists)
            return new DatabaseStartupPlan(DatabaseStartupAction.CreateDatabaseWithMigrations, RequiresBackup: false, ApplyMigrations: true);

        return pendingMigrationCount > 0
            ? new DatabaseStartupPlan(DatabaseStartupAction.BackupThenMigrate, RequiresBackup: true, ApplyMigrations: true)
            : new DatabaseStartupPlan(DatabaseStartupAction.NoMigrationNeeded, RequiresBackup: false, ApplyMigrations: false);
    }
}
