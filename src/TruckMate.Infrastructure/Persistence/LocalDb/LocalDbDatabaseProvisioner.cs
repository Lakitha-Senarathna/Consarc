using System.Data;
using Microsoft.Data.SqlClient;

namespace TruckMate.Infrastructure.Persistence.LocalDb;

public enum LocalDbProvisionOutcome
{
    /// <summary>The database was already registered in this account's LocalDB instance and was reused as it is.</summary>
    ReusedExisting = 1,

    /// <summary>No database or files existed: a new empty database was created with its MDF and LDF in the Database folder.</summary>
    Created = 2,

    /// <summary>The MDF/LDF of this account's database existed but the LocalDB instance had lost its registration: re-attached, data intact.</summary>
    AttachedExistingFiles = 3
}

public sealed record LocalDbProvisionResult(
    LocalDbProvisionOutcome Outcome,
    string InstanceName,
    string DatabaseName,
    string DataFilePath,
    string LogFilePath);

public sealed class LocalDbProvisionerOptions
{
    /// <summary>The Consarc Database folder (C:\ProgramData\TruckMate_Consarc\Database unless redirected for tests).</summary>
    public required string DatabaseDirectory { get; init; }

    /// <summary>Who is running the application. Defaults to the current Windows account.</summary>
    public Func<WindowsAccountInfo>? AccountProvider { get; init; }

    public TimeSpan LockTimeout { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// Makes the Consarc LocalDB database ready WITHOUT relying on connection-string tricks: it checks the instance, then
/// creates the database through the instance's master database with explicit MDF/LDF paths, or re-attaches existing files.
/// It never overwrites, replaces or deletes database files, never creates a second empty database next to existing files,
/// and refuses (with a clear message) when the files belong to another Windows account or cannot be opened.
/// Schema and data are NOT its job: EF Core migrations and the existing seeding run after it.
/// </summary>
public sealed class LocalDbDatabaseProvisioner
{
    private static readonly SemaphoreSlim InProcessGate = new(1, 1);

    private readonly LocalDbInstanceManager _instanceManager;
    private readonly LocalDbProvisionerOptions _options;

    public LocalDbDatabaseProvisioner(LocalDbInstanceManager instanceManager, LocalDbProvisionerOptions options)
    {
        _instanceManager = instanceManager;
        _options = options;
    }

    public async Task<LocalDbProvisionResult> EnsureDatabaseAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        var target = LocalDbTarget.Parse(connectionString);
        var folder = new LocalDbDatabaseFolder(_options.DatabaseDirectory, target.DatabaseName);
        var account = ResolveAccount();

        // The instance first: a missing LocalDB must be reported before anything is created on disk.
        await _instanceManager.EnsureRunningAsync(target.InstanceName, cancellationToken);

        await InProcessGate.WaitAsync(cancellationToken);
        try
        {
            folder.PrepareForUse(account);
            await using var initLock = await AcquireInitLockAsync(folder, cancellationToken);
            return await EnsureCoreAsync(target, folder, account, cancellationToken);
        }
        finally
        {
            InProcessGate.Release();
        }
    }

    private async Task<LocalDbProvisionResult> EnsureCoreAsync(
        LocalDbTarget target,
        LocalDbDatabaseFolder folder,
        WindowsAccountInfo account,
        CancellationToken cancellationToken)
    {
        var marker = folder.ReadOwnerMarker();
        var ownedByThisAccount = marker is not null && string.Equals(marker.OwnerSid, account.Sid, StringComparison.OrdinalIgnoreCase);

        await using var connection = new SqlConnection(target.MasterConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new LocalDbException(
                LocalDbFailureKind.InstanceCouldNotStart,
                $"TruckMate could not connect to SQL Server LocalDB instance '{target.InstanceName}'. Please contact system support.",
                ex);
        }

        var registered = await GetRegisteredDatabaseAsync(connection, target.DatabaseName, cancellationToken);
        if (registered is not null)
        {
            if (marker is not null && !ownedByThisAccount)
                throw OwnedByAnotherAccount(marker, folder);

            // The database TruckMate uses must be the one in the Consarc Database folder. A database of the same name that
            // lives somewhere else is not silently adopted, and no second one is created beside it.
            var elsewhere = registered.Files.FirstOrDefault(path =>
                !string.Equals(Path.GetFullPath(path), folder.DataFilePath, StringComparison.OrdinalIgnoreCase));
            if (elsewhere is not null)
            {
                throw new LocalDbException(
                    LocalDbFailureKind.DatabaseRegisteredElsewhere,
                    $"A database named '{target.DatabaseName}' already exists in SQL Server LocalDB, but its data file is not in the TruckMate database folder:" +
                    $"{Environment.NewLine}{elsewhere}{Environment.NewLine}{Environment.NewLine}" +
                    $"TruckMate expects it in {folder.Directory}. It did not use or change that database and did not create a new one. Please contact system support.");
            }

            if (!string.Equals(registered.State, "ONLINE", StringComparison.OrdinalIgnoreCase))
            {
                throw new LocalDbException(
                    LocalDbFailureKind.DatabaseNotOnline,
                    $"The TruckMate database exists but is not available (state: {registered.State}). TruckMate did not change it. " +
                    "Please restart the PC and try again, or contact system support.");
            }

            var missing = registered.Files.FirstOrDefault(path => !File.Exists(path));
            if (missing is not null)
            {
                throw new LocalDbException(
                    LocalDbFailureKind.DatabaseFilesMissing,
                    $"The TruckMate database is registered with SQL Server LocalDB, but its file is missing:{Environment.NewLine}{missing}{Environment.NewLine}{Environment.NewLine}" +
                    "TruckMate did NOT create a new database. Restore the file from a backup or contact system support.");
            }

            if (marker is null)
                folder.WriteOwnerMarker(account, target.DatabaseName, target.InstanceName);

            return Result(LocalDbProvisionOutcome.ReusedExisting, target, folder, registered.Files);
        }

        var dataExists = File.Exists(folder.DataFilePath);
        var logExists = File.Exists(folder.LogFilePath);

        if (!dataExists && logExists)
        {
            throw new LocalDbException(
                LocalDbFailureKind.OrphanLogFile,
                $"A database log file exists without its data file:{Environment.NewLine}{folder.LogFilePath}{Environment.NewLine}{Environment.NewLine}" +
                "TruckMate did not create a new database and did not change the file. Please contact system support.");
        }

        if (dataExists)
        {
            if (marker is null)
            {
                throw new LocalDbException(
                    LocalDbFailureKind.UnknownExistingFiles,
                    $"Database files already exist but were not created by TruckMate on this PC:{Environment.NewLine}{folder.DataFilePath}{Environment.NewLine}{Environment.NewLine}" +
                    "TruckMate did not attach, replace or delete them, and did not create a new database. Please contact system support.");
            }

            if (!ownedByThisAccount)
                throw OwnedByAnotherAccount(marker, folder);

            await AttachAsync(connection, target.DatabaseName, folder, logExists, cancellationToken);
            await EnsureOnlineAsync(connection, target.DatabaseName, folder, cancellationToken);
            return Result(LocalDbProvisionOutcome.AttachedExistingFiles, target, folder, new[] { folder.DataFilePath });
        }

        if (marker is not null)
        {
            // A database was created here before, yet its data file is gone: never answer that with a fresh empty database.
            throw new LocalDbException(
                LocalDbFailureKind.DatabaseFilesMissing,
                $"TruckMate created its database in this folder earlier, but the data file is now missing:{Environment.NewLine}{folder.DataFilePath}{Environment.NewLine}{Environment.NewLine}" +
                "TruckMate did NOT create a new empty database. Restore the database files from a backup, or contact system support.");
        }

        await CreateAsync(connection, target.DatabaseName, folder, cancellationToken);
        await EnsureOnlineAsync(connection, target.DatabaseName, folder, cancellationToken);
        folder.WriteOwnerMarker(account, target.DatabaseName, target.InstanceName);
        return Result(LocalDbProvisionOutcome.Created, target, folder, new[] { folder.DataFilePath });
    }

    private static LocalDbProvisionResult Result(
        LocalDbProvisionOutcome outcome,
        LocalDbTarget target,
        LocalDbDatabaseFolder folder,
        IReadOnlyCollection<string> dataFiles) =>
        new(outcome, target.InstanceName, target.DatabaseName, dataFiles.FirstOrDefault() ?? folder.DataFilePath, folder.LogFilePath);

    private static LocalDbException OwnedByAnotherAccount(LocalDbOwnerMarker marker, LocalDbDatabaseFolder folder) => new(
        LocalDbFailureKind.OwnedByAnotherWindowsAccount,
        $"The TruckMate database in {folder.Directory} belongs to the Windows account '{marker.OwnerAccount}'." +
        Environment.NewLine + Environment.NewLine +
        "SQL Server LocalDB cannot safely share one database between Windows accounts. Sign in with that account to use TruckMate, " +
        "or ask support to move this installation to a shared SQL Server Express instance. No new database was created.");

    // ---- SQL ------------------------------------------------------------------------------------------------------

    private sealed record RegisteredDatabase(string State, IReadOnlyList<string> Files);

    private static async Task<RegisteredDatabase?> GetRegisteredDatabaseAsync(
        SqlConnection connection, string database, CancellationToken cancellationToken)
    {
        string? state;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT state_desc FROM sys.databases WHERE name = @name";
            command.Parameters.Add("@name", SqlDbType.NVarChar, 128).Value = database;
            state = (string?)await command.ExecuteScalarAsync(cancellationToken);
        }

        if (state is null)
            return null;

        var files = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT physical_name FROM sys.master_files WHERE database_id = DB_ID(@name) AND type = 0";
            command.Parameters.Add("@name", SqlDbType.NVarChar, 128).Value = database;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                files.Add(reader.GetString(0));
        }

        return new RegisteredDatabase(state, files);
    }

    // CREATE/ATTACH take file names as literals, so the statement is assembled on the server from parameters:
    // QUOTENAME for identifiers and REPLACE-doubled quotes for the paths. No client-side string concatenation of values.
    private const string QuoteFile = "N'''' + REPLACE(@{0}, N'''', N'''''') + N''''";

    private static async Task CreateAsync(
        SqlConnection connection, string database, LocalDbDatabaseFolder folder, CancellationToken cancellationToken)
    {
        var sql = $$"""
            DECLARE @sql nvarchar(max) =
                N'CREATE DATABASE ' + QUOTENAME(@db) +
                N' ON PRIMARY (NAME = ' + QUOTENAME(@dataName) + N', FILENAME = ' + {{string.Format(QuoteFile, "mdf")}} + N')' +
                N' LOG ON (NAME = ' + QUOTENAME(@logName) + N', FILENAME = ' + {{string.Format(QuoteFile, "ldf")}} + N')';
            EXEC (@sql);
            """;

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 120;
            command.CommandText = sql;
            command.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = database;
            command.Parameters.Add("@dataName", SqlDbType.NVarChar, 128).Value = database;
            command.Parameters.Add("@logName", SqlDbType.NVarChar, 128).Value = database + "_log";
            command.Parameters.Add("@mdf", SqlDbType.NVarChar, 260).Value = folder.DataFilePath;
            command.Parameters.Add("@ldf", SqlDbType.NVarChar, 260).Value = folder.LogFilePath;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new LocalDbException(
                LocalDbFailureKind.CreateFailed,
                $"TruckMate could not create its database files in {folder.Directory}. Nothing existing was changed. " +
                "Please make sure the PC has free disk space and contact system support.",
                ex);
        }
    }

    private static async Task AttachAsync(
        SqlConnection connection, string database, LocalDbDatabaseFolder folder, bool attachLog, CancellationToken cancellationToken)
    {
        var logClause = attachLog ? $$""" + N', (FILENAME = ' + {{string.Format(QuoteFile, "ldf")}} + N')'""" : string.Empty;
        var sql = $$"""
            DECLARE @sql nvarchar(max) =
                N'CREATE DATABASE ' + QUOTENAME(@db) +
                N' ON (FILENAME = ' + {{string.Format(QuoteFile, "mdf")}} + N')'{{logClause}} +
                N' FOR ATTACH';
            EXEC (@sql);
            """;

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 120;
            command.CommandText = sql;
            command.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = database;
            command.Parameters.Add("@mdf", SqlDbType.NVarChar, 260).Value = folder.DataFilePath;
            if (attachLog)
                command.Parameters.Add("@ldf", SqlDbType.NVarChar, 260).Value = folder.LogFilePath;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new LocalDbException(
                LocalDbFailureKind.FilesCannotBeAttached,
                $"The TruckMate database files exist but SQL Server LocalDB could not open them:{Environment.NewLine}{folder.DataFilePath}{Environment.NewLine}{Environment.NewLine}" +
                "The files were not changed and no new database was created. They may be in use by another Windows account, damaged, " +
                "or from a newer SQL Server version. Please contact system support.",
                ex);
        }
    }

    private static async Task EnsureOnlineAsync(
        SqlConnection connection, string database, LocalDbDatabaseFolder folder, CancellationToken cancellationToken)
    {
        var registered = await GetRegisteredDatabaseAsync(connection, database, cancellationToken);
        if (registered is null || !string.Equals(registered.State, "ONLINE", StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalDbException(
                LocalDbFailureKind.DatabaseNotOnline,
                $"The TruckMate database was prepared in {folder.Directory} but is not online (state: {registered?.State ?? "missing"}). " +
                "Please contact system support.");
        }
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    private WindowsAccountInfo ResolveAccount()
    {
        if (_options.AccountProvider is not null)
            return _options.AccountProvider();

        if (!OperatingSystem.IsWindows())
        {
            throw new LocalDbException(
                LocalDbFailureKind.UnsupportedOperatingSystem,
                "SQL Server Express LocalDB is available only on Windows.");
        }

        return WindowsAccountInfo.Current();
    }

    /// <summary>
    /// Cross-process guard so database creation and migrations never run twice at once (for example two Windows sessions
    /// starting the application together). Held only while the database is being prepared.
    /// </summary>
    private async Task<FileStream> AcquireInitLockAsync(LocalDbDatabaseFolder folder, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + _options.LockTimeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(folder.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(250, cancellationToken);
            }
            catch (IOException ex)
            {
                throw new LocalDbException(
                    LocalDbFailureKind.InitializationBusy,
                    "Another TruckMate start-up is preparing the database right now. Please wait a moment and try again.",
                    ex);
            }
        }
    }
}
