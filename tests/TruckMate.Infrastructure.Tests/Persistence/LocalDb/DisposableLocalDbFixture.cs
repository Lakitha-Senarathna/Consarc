using System.Diagnostics;
using FluentAssertions;
using Microsoft.Data.SqlClient;

namespace TruckMate.Infrastructure.Tests.Persistence.LocalDb;

/// <summary>
/// A throw-away SQL Server LocalDB instance (name starts with TmCnsTest) plus a temp folder for its files. The shared default
/// instance (MSSQLLocalDB) and every existing instance are never touched: this fixture only ever creates and deletes ITS OWN
/// instance, and refuses to delete anything whose name does not carry the test prefix.
/// </summary>
public sealed class DisposableLocalDbFixture : IAsyncLifetime
{
    public const string InstancePrefix = "TmCnsTest";

    public string InstanceName { get; } = InstancePrefix + Guid.NewGuid().ToString("N")[..10];

    /// <summary>Temp root that stands in for C:\ProgramData\TruckMate_Consarc in these tests.</summary>
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "tm-localdb-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Root);
        (await RunAsync("create " + InstanceName)).Should().Be(0, "the disposable LocalDB instance must be creatable");
        (await RunAsync("start " + InstanceName)).Should().Be(0);
    }

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        if (InstanceName.StartsWith(InstancePrefix, StringComparison.Ordinal))
        {
            await RunAsync("stop " + InstanceName + " -k");
            await RunAsync("delete " + InstanceName);
        }

        for (var attempt = 0; attempt < 5 && Directory.Exists(Root); attempt++)
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                await Task.Delay(500);
            }
            catch (UnauthorizedAccessException)
            {
                await Task.Delay(500);
            }
        }
    }

    public string ConnectionString(string database) =>
        $@"Server=(localdb)\{InstanceName};Database={database};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;Connection Timeout=30";

    public string MasterConnectionString =>
        $@"Server=(localdb)\{InstanceName};Database=master;Trusted_Connection=True;TrustServerCertificate=True;Pooling=False;Connection Timeout=30";

    /// <summary>A fresh Database folder inside the temp root (never created: the provisioner does that).</summary>
    public string NewDatabaseDirectory(string? folderName = null) => Path.Combine(Root, folderName ?? Guid.NewGuid().ToString("N")[..8], "Database");

    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(MasterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? default : (T)Convert.ChangeType(result, typeof(T));
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(MasterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 60;
        await command.ExecuteNonQueryAsync();
    }

    public Task<string?> StateOfAsync(string database) =>
        ScalarAsync<string>("SELECT state_desc FROM sys.databases WHERE name = @n", ("@n", database));

    /// <summary>Removes the database registration but keeps the files (what losing a LocalDB instance looks like).</summary>
    public async Task DetachAsync(string database)
    {
        SqlConnection.ClearAllPools();
        await ExecuteAsync($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; EXEC sp_detach_db @dbname = N'{database}', @skipchecks = 'true';");
    }

    public async Task DropAsync(string database)
    {
        SqlConnection.ClearAllPools();
        if (await StateOfAsync(database) is not null)
            await ExecuteAsync($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}];");
    }

    private static async Task<int> RunAsync(string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("sqllocaldb.exe", arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        process.Start();
        await process.StandardOutput.ReadToEndAsync();
        await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode;
    }
}

[CollectionDefinition(Name)]
public sealed class DisposableLocalDbCollection : ICollectionFixture<DisposableLocalDbFixture>
{
    public const string Name = "Disposable LocalDB";
}
