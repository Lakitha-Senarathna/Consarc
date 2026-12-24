using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using TruckMate.Infrastructure.Persistence.LocalDb;
using TruckMate.Infrastructure.Persistence.Startup;
using TruckMate.Infrastructure.System;

namespace TruckMate.Infrastructure.Tests.Persistence.LocalDb;

/// <summary>Missing/broken LocalDB, connection-string parsing and the Consarc database path. No database is touched.</summary>
[SupportedOSPlatform("windows")]
public sealed class LocalDbPrerequisiteAndTargetTests
{
    private sealed class ScriptedCli : ILocalDbCli
    {
        private readonly Func<string, LocalDbCliResult> _handler;
        public List<string> Calls { get; } = new();

        public ScriptedCli(Func<string, LocalDbCliResult> handler) => _handler = handler;

        public Task<LocalDbCliResult> RunAsync(string arguments, CancellationToken cancellationToken = default)
        {
            Calls.Add(arguments);
            return Task.FromResult(_handler(arguments));
        }
    }

    private static LocalDbCliResult Ok() => new(0, "ok", string.Empty, false, null);
    private static LocalDbCliResult Failed() => new(1, string.Empty, "failed", false, null);
    private static LocalDbCliResult Missing() => new(-1, string.Empty, "not found", true, new global::System.ComponentModel.Win32Exception(2));

    private const string ConsarcConnection =
        @"Server=(localdb)\MSSQLLocalDB;Database=TruckMate_ConsarcDB;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;Connection Timeout=30";

    // ---- LocalDB prerequisite handling ------------------------------------------------------------------------------

    [Fact]
    public async Task WhenLocalDbIsNotInstalled_TheErrorSaysSo_AndNothingIsCreatedOnDisk()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tm-missing-localdb-" + Guid.NewGuid().ToString("N"), "Database");
        var provisioner = new LocalDbDatabaseProvisioner(
            new LocalDbInstanceManager(new ScriptedCli(_ => Missing())),
            new LocalDbProvisionerOptions { DatabaseDirectory = directory });

        var attempt = () => provisioner.EnsureDatabaseAsync(ConsarcConnection);

        var exception = (await attempt.Should().ThrowAsync<LocalDbException>()).Which;
        exception.Kind.Should().Be(LocalDbFailureKind.LocalDbNotInstalled);
        exception.Message.Should().Contain("LocalDB is not installed").And.Contain("SqlLocalDB.msi");
        Directory.Exists(directory).Should().BeFalse("no folder or file is created before LocalDB is known to be present");
    }

    [Fact]
    public async Task SqlLocalDbExecutableThatDoesNotExist_IsTreatedAsNotInstalled()
    {
        var manager = new LocalDbInstanceManager(new SqlLocalDbCli(@"C:\definitely\not\here\sqllocaldb.exe"));

        var attempt = () => manager.EnsureRunningAsync("MSSQLLocalDB");

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.LocalDbNotInstalled);
    }

    private static LocalDbCliResult Listing(params string[] instances) => new(0, string.Join(Environment.NewLine, instances), string.Empty, false, null);

    [Fact]
    public async Task AnInstanceThatDoesNotExistYet_IsCreatedThenStarted_ForTheCurrentAccount()
    {
        ScriptedCli? cli = null;
        cli = new ScriptedCli(args => args switch
        {
            "info" => cli!.Calls.Contains("create MSSQLLocalDB") ? Listing("ProjectModels", "MSSQLLocalDB") : Listing("ProjectModels"),
            "create MSSQLLocalDB" => Ok(),
            _ => Ok()
        });

        await new LocalDbInstanceManager(cli).EnsureRunningAsync("MSSQLLocalDB");

        cli.Calls.Should().Equal("info", "create MSSQLLocalDB", "info", "start MSSQLLocalDB");
    }

    [Fact]
    public async Task AnExistingInstance_IsOnlyStarted()
    {
        var cli = new ScriptedCli(args => args == "info" ? Listing("ProjectModels", "mssqllocaldb") : Ok());

        await new LocalDbInstanceManager(cli).EnsureRunningAsync("MSSQLLocalDB");

        cli.Calls.Should().Equal("info", "start MSSQLLocalDB");
    }

    [Fact]
    public async Task SqlLocalDbReportsFailureWithExitCodeZero_SoTheInstanceListDecides()
    {
        // The real tool prints "instance doesn't exist" / "does not exist" and still exits with 0.
        var cli = new ScriptedCli(args => args == "info" ? Listing("ProjectModels") : Ok());

        var attempt = () => new LocalDbInstanceManager(cli).EnsureRunningAsync("MSSQLLocalDB");

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.InstanceUnavailable);
        cli.Calls.Should().NotContain("start MSSQLLocalDB", "an instance that does not exist is never 'started'");
    }

    [Fact]
    public async Task AnInstanceThatCannotBeCreated_OrStarted_IsReportedWithItsOwnMessage()
    {
        var cannotCreate = new ScriptedCli(args => args == "info" ? Listing("ProjectModels") : args.StartsWith("create", StringComparison.Ordinal) ? Failed() : Ok());
        var create = () => new LocalDbInstanceManager(cannotCreate).EnsureRunningAsync("MSSQLLocalDB");
        (await create.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.InstanceUnavailable);

        var cannotStart = new ScriptedCli(args => args == "info" ? Listing("MSSQLLocalDB") : args.StartsWith("start", StringComparison.Ordinal) ? Failed() : Ok());
        var start = () => new LocalDbInstanceManager(cannotStart).EnsureRunningAsync("MSSQLLocalDB");
        (await start.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.InstanceCouldNotStart);
    }

    [Theory]
    [InlineData("MSSQL LocalDB; calc")]
    [InlineData("a&b")]
    [InlineData("")]
    public async Task UnsafeInstanceNames_NeverReachTheCommandLine(string instance)
    {
        var cli = new ScriptedCli(_ => Ok());

        var attempt = () => new LocalDbInstanceManager(cli).EnsureRunningAsync(instance);

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.InvalidConfiguration);
        cli.Calls.Should().BeEmpty();
    }

    [Fact]
    public void StartupMessages_ForLocalDb_AreNotTheSqlExpressMessages()
    {
        var message = DatabaseStartupMessages.For(DatabaseStartupFailureKind.ServerUnavailable, @"(localdb)\MSSQLLocalDB", "TruckMate_ConsarcDB");
        message.Should().Contain("LocalDB").And.NotContain("SQLEXPRESS");

        var login = DatabaseStartupMessages.For(DatabaseStartupFailureKind.LoginFailed, @"(localdb)\MSSQLLocalDB", "TruckMate_ConsarcDB");
        login.Should().Contain("one Windows account");

        // Other servers keep their existing wording.
        DatabaseStartupMessages.For(DatabaseStartupFailureKind.ServerUnavailable, @".\SQLEXPRESS", "x").Should().Contain("SQLEXPRESS");
    }

    // ---- connection string -------------------------------------------------------------------------------------------

    [Fact]
    public void TheConsarcConnection_ResolvesToTheDefaultInstance_AndTheConsarcDatabase()
    {
        var target = LocalDbTarget.Parse(ConsarcConnection);

        target.InstanceName.Should().Be("MSSQLLocalDB");
        target.DatabaseName.Should().Be("TruckMate_ConsarcDB");

        var master = new SqlConnectionStringBuilder(target.MasterConnectionString);
        master.InitialCatalog.Should().Be("master");
        master.DataSource.Should().Be(@"(localdb)\MSSQLLocalDB");
        master.Pooling.Should().BeFalse();
        master.ConnectTimeout.Should().BeGreaterThanOrEqualTo(30);
        master.AttachDBFilename.Should().BeEmpty();
    }

    [Theory]
    [InlineData(@"Server=.\SQLEXPRESS;Database=TruckMate_ConsarcDB;Trusted_Connection=True")]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;AttachDbFilename=C:\x\y.mdf;Database=TruckMate_ConsarcDB;Trusted_Connection=True")]
    [InlineData(@"Server=(localdb)\;Database=TruckMate_ConsarcDB;Trusted_Connection=True")]
    [InlineData("not a connection string")]
    [InlineData("")]
    public void ConnectionStrings_ThatAreNotAPlainLocalDbTarget_AreRejected(string connectionString)
    {
        var parse = () => LocalDbTarget.Parse(connectionString);

        parse.Should().Throw<LocalDbException>().Which.Kind.Should().Be(LocalDbFailureKind.InvalidConfiguration);
    }

    [Theory]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;Database=x", true)]
    [InlineData(@"Server=(LocalDB)\Other;Database=x", true)]
    [InlineData(@"Server=.\SQLEXPRESS;Database=x", false)]
    [InlineData("", false)]
    public void LocalDbDetection(string connectionString, bool expected)
    {
        LocalDbTarget.IsLocalDb(connectionString).Should().Be(expected);
    }

    // ---- customer path isolation --------------------------------------------------------------------------------------

    [Fact]
    public void TheDatabaseFolder_IsInsideTheConsarcRoot_AndNotCreatedByEnsureDirectories()
    {
        var consarc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TruckMate_Consarc");
        Path.Combine(TruckMateRuntimePaths.ResolveRoot(null), "Database").Should().Be(Path.Combine(consarc, "Database"));
        Path.GetRelativePath(TruckMateRuntimePaths.RootDirectory, TruckMateRuntimePaths.DatabaseDirectory).Should().Be("Database");

        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "TruckMate.Infrastructure", "System", "TruckMateRuntimePaths.cs"));
        var ensure = source[source.IndexOf("public static void EnsureDirectories", StringComparison.Ordinal)..];
        ensure.Should().NotContain("DatabaseDirectory", "the provisioner creates and protects the Database folder itself");
    }

    [Fact]
    public void TheExpectedFileNames_AreTheConsarcDatabaseNames()
    {
        var folder = new LocalDbDatabaseFolder(@"C:\ProgramData\TruckMate_Consarc\Database", "TruckMate_ConsarcDB");

        folder.DataFilePath.Should().Be(@"C:\ProgramData\TruckMate_Consarc\Database\TruckMate_ConsarcDB.mdf");
        folder.LogFilePath.Should().Be(@"C:\ProgramData\TruckMate_Consarc\Database\TruckMate_ConsarcDB_log.ldf");
    }

    [Fact]
    public void NoLocalDbSourceFile_NamesAnotherCustomer_OrHardCodesProgramData()
    {
        var folder = Path.Combine(RepoRoot(), "src", "TruckMate.Infrastructure", "Persistence", "LocalDb");
        var files = Directory.GetFiles(folder, "*.cs");
        files.Should().NotBeEmpty();

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            text.Should().NotContainEquivalentOf("ECOSpices", file);
            text.Should().NotContainEquivalentOf("EcoSolution", file);
            text.Should().NotContain("CommonApplicationData", file);
            text.Should().NotContain("EnsureCreated", file);
        }
    }

    [Fact]
    public void TheApplicationConnection_UsesTheConsarcDatabaseOnTheDefaultLocalDbInstance_WithoutAttachDbFilename()
    {
        var settings = File.ReadAllText(Path.Combine(RepoRoot(), "src", "TruckMate.Presentation.Wpf", "appsettings.json"));
        using var document = global::System.Text.Json.JsonDocument.Parse(settings);
        var connection = document.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString()!;

        connection.Should().Be(ConsarcConnection);
        LocalDbTarget.Parse(connection).DatabaseName.Should().Be("TruckMate_ConsarcDB");
        connection.Should().NotContainEquivalentOf("AttachDbFilename").And.NotContainEquivalentOf("SQLEXPRESS");
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TruckMate.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (TruckMate.sln) not found.");
    }
}
