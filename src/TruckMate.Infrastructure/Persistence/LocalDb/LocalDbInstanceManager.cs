using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace TruckMate.Infrastructure.Persistence.LocalDb;

public sealed record LocalDbCliResult(int ExitCode, string Output, string Error, bool ExecutableMissing, Exception? Exception);

/// <summary>Runs the SQL Server LocalDB command-line tool (sqllocaldb.exe). Abstracted so a missing LocalDB can be tested.</summary>
public interface ILocalDbCli
{
    Task<LocalDbCliResult> RunAsync(string arguments, CancellationToken cancellationToken = default);
}

public sealed class SqlLocalDbCli : ILocalDbCli
{
    private readonly string _executable;
    private readonly TimeSpan _timeout;

    public SqlLocalDbCli(string executable = "sqllocaldb.exe", TimeSpan? timeout = null)
    {
        _executable = executable;
        _timeout = timeout ?? TimeSpan.FromSeconds(30);
    }

    public async Task<LocalDbCliResult> RunAsync(string arguments, CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _executable,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            return new LocalDbCliResult(process.ExitCode, await outputTask, await errorTask, false, null);
        }
        catch (Win32Exception ex)
        {
            return new LocalDbCliResult(-1, string.Empty, ex.Message, true, ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            return new LocalDbCliResult(-1, string.Empty, "The SQL Server LocalDB command timed out.", false, ex);
        }
        catch (Exception ex)
        {
            return new LocalDbCliResult(-1, string.Empty, ex.Message, false, ex);
        }
    }
}

/// <summary>
/// Makes sure the LocalDB instance named in the connection string exists and is running for the CURRENT Windows account.
/// (LocalDB instances belong to a Windows user.) Nothing else is touched.
/// </summary>
public sealed class LocalDbInstanceManager
{
    private static readonly Regex InstanceNamePattern = new(@"^[A-Za-z0-9_.\-]{1,128}$", RegexOptions.Compiled);
    private static readonly char[] NewLines = { (char)13, (char)10 };
    private readonly ILocalDbCli _cli;

    public LocalDbInstanceManager(ILocalDbCli cli)
    {
        _cli = cli;
    }

    public async Task EnsureRunningAsync(string instanceName, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new LocalDbException(
                LocalDbFailureKind.UnsupportedOperatingSystem,
                "SQL Server Express LocalDB is available only on Windows.");
        }

        if (!InstanceNamePattern.IsMatch(instanceName))
            throw new LocalDbException(LocalDbFailureKind.InvalidConfiguration, "The configured LocalDB instance name is not valid.");

        // sqllocaldb.exe returns exit code 0 even when a command fails ("instance doesn't exist"), so success is judged by what
        // the tool prints (the plain list of instance names is language independent), never by the exit code alone.
        var existing = await ListInstancesAsync(cancellationToken);
        if (!existing.Contains(instanceName, StringComparer.OrdinalIgnoreCase))
        {
            var create = await _cli.RunAsync($"create {instanceName}", cancellationToken);
            if (create.ExecutableMissing)
                throw NotInstalled(create.Exception);

            var afterCreate = await ListInstancesAsync(cancellationToken);
            if (create.ExitCode != 0 || !afterCreate.Contains(instanceName, StringComparer.OrdinalIgnoreCase))
            {
                throw new LocalDbException(
                    LocalDbFailureKind.InstanceUnavailable,
                    $"SQL Server LocalDB is installed, but its instance '{instanceName}' is not available for this Windows account and could not be created. " +
                    "Please contact system support.",
                    create.Exception ?? new InvalidOperationException(Truncate(create.Output + " " + create.Error)));
            }
        }

        var start = await _cli.RunAsync($"start {instanceName}", cancellationToken);
        if (start.ExecutableMissing)
            throw NotInstalled(start.Exception);

        if (start.ExitCode != 0)
        {
            throw new LocalDbException(
                LocalDbFailureKind.InstanceCouldNotStart,
                $"SQL Server LocalDB instance '{instanceName}' could not be started for this Windows account. " +
                "Please restart the PC and try again, or contact system support.",
                start.Exception ?? new InvalidOperationException(Truncate(start.Output + " " + start.Error)));
        }
    }

    private async Task<IReadOnlyList<string>> ListInstancesAsync(CancellationToken cancellationToken)
    {
        var list = await _cli.RunAsync("info", cancellationToken);
        if (list.ExecutableMissing)
            throw NotInstalled(list.Exception);

        return list.Output
            .Split(NewLines, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    private static LocalDbException NotInstalled(Exception? inner) => new(
        LocalDbFailureKind.LocalDbNotInstalled,
        "Microsoft SQL Server Express LocalDB is not installed on this PC." + Environment.NewLine + Environment.NewLine +
        "TruckMate Consarc needs SQL Server Express LocalDB (version 2019 or later, 64-bit). Please install it " +
        "(the installer package 'SqlLocalDB.msi', free from Microsoft) and start TruckMate again.",
        inner);

    private static string Truncate(string text) => text.Length <= 300 ? text.Trim() : text[..300].Trim();
}

/// <summary>The LocalDB target described by the application's connection string.</summary>
public sealed record LocalDbTarget(string InstanceName, string DatabaseName, string MasterConnectionString)
{
    private static readonly Regex DatabaseNamePattern = new(@"^[A-Za-z0-9_]{1,100}$", RegexOptions.Compiled);
    private const string DataSourcePrefix = "(localdb)\\";

    public static bool IsLocalDb(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return false;

        try
        {
            return new SqlConnectionStringBuilder(connectionString).DataSource
                .Trim().StartsWith(DataSourcePrefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public static LocalDbTarget Parse(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new LocalDbException(LocalDbFailureKind.InvalidConfiguration, "The database connection string is missing.");

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException ex)
        {
            throw new LocalDbException(LocalDbFailureKind.InvalidConfiguration, "The database connection string is not valid.", ex);
        }

        var dataSource = builder.DataSource.Trim();
        if (!dataSource.StartsWith(DataSourcePrefix, StringComparison.OrdinalIgnoreCase) || dataSource.Length == DataSourcePrefix.Length)
        {
            throw new LocalDbException(
                LocalDbFailureKind.InvalidConfiguration,
                "The database connection string does not point at a SQL Server LocalDB instance (expected '(localdb)\\<instance>').");
        }

        if (!string.IsNullOrWhiteSpace(builder.AttachDBFilename))
        {
            throw new LocalDbException(
                LocalDbFailureKind.InvalidConfiguration,
                "The connection string must not contain AttachDbFilename: TruckMate creates and attaches the database files itself, " +
                "inside its own Database folder.");
        }

        var database = builder.InitialCatalog.Trim();
        if (!DatabaseNamePattern.IsMatch(database))
        {
            throw new LocalDbException(
                LocalDbFailureKind.InvalidConfiguration,
                "The configured database name is missing or contains characters other than letters, digits and underscore.");
        }

        var master = new SqlConnectionStringBuilder(builder.ConnectionString)
        {
            InitialCatalog = "master",
            AttachDBFilename = string.Empty,
            Pooling = false,
            ConnectTimeout = Math.Max(builder.ConnectTimeout, 30)
        };

        return new LocalDbTarget(dataSource[DataSourcePrefix.Length..], database, master.ConnectionString);
    }
}
