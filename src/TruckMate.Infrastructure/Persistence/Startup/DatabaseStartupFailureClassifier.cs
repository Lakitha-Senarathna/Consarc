using Microsoft.Data.SqlClient;

namespace TruckMate.Infrastructure.Persistence.Startup;

public enum DatabaseStartupStage
{
    /// <summary>Connecting to master and checking whether the target database exists.</summary>
    Probe = 1,
    Backup = 2,
    Migrate = 3,
    Seed = 4,
    Validate = 5
}

public enum DatabaseStartupFailureKind
{
    ServerUnavailable = 1,
    LoginFailed = 2,
    CreateDatabasePermissionDenied = 3,
    CreateDatabaseFailed = 4,
    BackupFailed = 5,
    MigrationFailed = 6,
    SeedFailed = 7,
    ReadinessFailed = 8,
    Unknown = 9
}

/// <summary>
/// Turns a startup failure into one actionable category. The key distinction: SQL Server being reachable but
/// refusing CREATE DATABASE is a permission problem, not a "database connection failed" problem.
/// </summary>
public static class DatabaseStartupFailureClassifier
{
    // Network / instance not found / timeout / connection refused.
    private static readonly HashSet<int> ServerUnavailableErrors = new() { -2, -1, 2, 26, 40, 53, 258, 10060, 10061, 11001 };

    // Login failed for the Windows account.
    private static readonly HashSet<int> LoginFailedErrors = new() { 18452, 18456 };

    // CREATE DATABASE permission denied in master / permission denied / user lacks permission.
    private static readonly HashSet<int> PermissionDeniedErrors = new() { 229, 262, 15247 };

    public static DatabaseStartupFailureKind Classify(
        DatabaseStartupStage stage,
        bool? databaseExists,
        Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var numbers = new List<int>();
        var sawSqlException = false;
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is not SqlException sql)
                continue;

            sawSqlException = true;
            numbers.Add(sql.Number);
            foreach (SqlError error in sql.Errors)
                numbers.Add(error.Number);
        }

        return Classify(stage, databaseExists, numbers, sawSqlException);
    }

    public static DatabaseStartupFailureKind Classify(
        DatabaseStartupStage stage,
        bool? databaseExists,
        IReadOnlyCollection<int> sqlErrorNumbers,
        bool sawSqlException)
    {
        ArgumentNullException.ThrowIfNull(sqlErrorNumbers);

        switch (stage)
        {
            case DatabaseStartupStage.Backup:
                return DatabaseStartupFailureKind.BackupFailed;
            case DatabaseStartupStage.Seed:
                return DatabaseStartupFailureKind.SeedFailed;
            case DatabaseStartupStage.Validate:
                return DatabaseStartupFailureKind.ReadinessFailed;
        }

        if (sqlErrorNumbers.Any(LoginFailedErrors.Contains))
            return DatabaseStartupFailureKind.LoginFailed;

        if (sqlErrorNumbers.Any(ServerUnavailableErrors.Contains))
            return DatabaseStartupFailureKind.ServerUnavailable;

        if (stage == DatabaseStartupStage.Probe)
        {
            // Failing to even open master with a SQL error means SQL Server cannot be used from here.
            return sawSqlException
                ? DatabaseStartupFailureKind.ServerUnavailable
                : DatabaseStartupFailureKind.Unknown;
        }

        // Migrate stage.
        if (databaseExists == false)
        {
            return sqlErrorNumbers.Any(PermissionDeniedErrors.Contains)
                ? DatabaseStartupFailureKind.CreateDatabasePermissionDenied
                : DatabaseStartupFailureKind.CreateDatabaseFailed;
        }

        return DatabaseStartupFailureKind.MigrationFailed;
    }
}

public static class DatabaseStartupMessages
{
    public static string For(DatabaseStartupFailureKind kind, string server, string database)
    {
        if (server.TrimStart().StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase))
        {
            switch (kind)
            {
                case DatabaseStartupFailureKind.ServerUnavailable:
                    return "SQL Server Express LocalDB could not be reached." + Environment.NewLine + Environment.NewLine +
                           $"TruckMate could not connect to '{server}'. Please make sure Microsoft SQL Server Express LocalDB is installed " +
                           "and start TruckMate again. If it keeps happening, restart the PC or contact system support.";
                case DatabaseStartupFailureKind.LoginFailed:
                case DatabaseStartupFailureKind.CreateDatabasePermissionDenied:
                    return "SQL Server LocalDB did not accept this Windows account." + Environment.NewLine + Environment.NewLine +
                           $"LocalDB databases belong to one Windows account. Sign in with the account that first started TruckMate on this PC " +
                           $"(the {database} database was not changed), or contact system support.";
            }
        }
        return kind switch
        {
            DatabaseStartupFailureKind.ServerUnavailable =>
                "Microsoft SQL Server Express is required." + Environment.NewLine + Environment.NewLine +
                $"TruckMate could not reach SQL Server at '{server}'. Please install Microsoft SQL Server Express " +
                "(instance SQLEXPRESS), make sure its service is running, and start TruckMate again.",

            DatabaseStartupFailureKind.LoginFailed =>
                "TruckMate reached SQL Server, but SQL Server did not accept this Windows account." + Environment.NewLine + Environment.NewLine +
                "Please run the first startup using the SQL Server administrator account, or ask your administrator " +
                "to add this Windows account as a SQL Server login.",

            DatabaseStartupFailureKind.CreateDatabasePermissionDenied =>
                $"TruckMate connected to SQL Server, but this Windows account does not have permission to create the {database} database." +
                Environment.NewLine + Environment.NewLine +
                "Please run the first startup using the SQL Server administrator account or grant this Windows account " +
                "permission to create the database.",

            DatabaseStartupFailureKind.CreateDatabaseFailed =>
                "TruckMate could connect to SQL Server but could not create or initialize the application database. " +
                "The technical details were written to the startup log. Please contact system support.",

            DatabaseStartupFailureKind.BackupFailed =>
                "TruckMate could not create the required database backup, so the database was not upgraded. " +
                "Please contact system support.",

            DatabaseStartupFailureKind.MigrationFailed =>
                "TruckMate could not upgrade its database to the latest version. The backup taken before the upgrade was kept. " +
                "The technical details were written to the startup log. Please contact system support.",

            DatabaseStartupFailureKind.SeedFailed =>
                "TruckMate could not finish preparing the required starting data in its database. " +
                "Nothing was duplicated and the step is safe to retry. The technical details were written to the startup log. " +
                "Please contact system support.",

            DatabaseStartupFailureKind.ReadinessFailed =>
                "TruckMate's database is missing required data. The details were written to the startup log. " +
                "Please contact system support.",

            _ =>
                "TruckMate could not connect to or initialize its database. Please make sure SQL Server is running and contact system support."
        };
    }
}
