using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using TruckMate.Infrastructure.Persistence.LocalDb;

namespace TruckMate.Infrastructure.Tests.Persistence.LocalDb;

/// <summary>
/// Real SQL Server LocalDB, but only a disposable instance and a temp folder: fresh creation with explicit MDF/LDF paths,
/// reuse, re-attach, and every refusal path (another Windows account, damaged files, missing files, offline database...).
/// </summary>
[Collection(DisposableLocalDbCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class LocalDbProvisionerTests
{
    private static readonly WindowsAccountInfo OtherAccount = new("S-1-5-21-1111111111-2222222222-3333333333-1001", @"OTHERPC\other.operator");

    private readonly DisposableLocalDbFixture _env;

    public LocalDbProvisionerTests(DisposableLocalDbFixture env)
    {
        _env = env;
    }

    private LocalDbDatabaseProvisioner NewProvisioner(string directory, WindowsAccountInfo? account = null, ILocalDbCli? cli = null) =>
        new(new LocalDbInstanceManager(cli ?? new SqlLocalDbCli()),
            new LocalDbProvisionerOptions
            {
                DatabaseDirectory = directory,
                AccountProvider = account is null ? null : () => account,
                LockTimeout = TimeSpan.FromSeconds(20)
            });

    private static string NewDatabaseName() => "ProvTest_" + Guid.NewGuid().ToString("N")[..8];

    // ---- 1 / 2: fresh initialization ------------------------------------------------------------------------------

    [Fact]
    public async Task FreshStart_CreatesTheDatabaseWithExplicitMdfAndLdf_InTheDatabaseFolder()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();

        var result = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        result.Outcome.Should().Be(LocalDbProvisionOutcome.Created);
        result.InstanceName.Should().Be(_env.InstanceName);
        result.DataFilePath.Should().Be(Path.Combine(directory, database + ".mdf"));
        result.LogFilePath.Should().Be(Path.Combine(directory, database + "_log.ldf"));
        File.Exists(result.DataFilePath).Should().BeTrue();
        File.Exists(result.LogFilePath).Should().BeTrue();
        (await _env.StateOfAsync(database)).Should().Be("ONLINE");

        // The files SQL Server registered are exactly the ones in the Consarc Database folder.
        (await _env.ScalarAsync<string>("SELECT physical_name FROM sys.master_files WHERE database_id = DB_ID(@n) AND type = 0", ("@n", database)))
            .Should().Be(result.DataFilePath);
        (await _env.ScalarAsync<string>("SELECT physical_name FROM sys.master_files WHERE database_id = DB_ID(@n) AND type = 1", ("@n", database)))
            .Should().Be(result.LogFilePath);

        File.Exists(Path.Combine(directory, LocalDbDatabaseFolder.OwnerMarkerFileName)).Should().BeTrue();
        File.Exists(Path.Combine(directory, LocalDbDatabaseFolder.LockFileName)).Should().BeFalse("the init lock is released");
    }

    [Fact]
    public async Task TheDatabaseFolder_IsProtected_OnlySystemAdministratorsAndTheOwningAccount()
    {
        var directory = _env.NewDatabaseDirectory();
        await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(NewDatabaseName()));

        var security = new DirectoryInfo(directory).GetAccessControl();
        security.AreAccessRulesProtected.Should().BeTrue("inheritance from ProgramData is cut");

        var sids = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Where(r => r.AccessControlType == AccessControlType.Allow)
            .Select(r => ((SecurityIdentifier)r.IdentityReference).Value)
            .ToList();

        sids.Should().Contain("S-1-5-18", "SYSTEM");
        sids.Should().Contain("S-1-5-32-544", "Administrators");
        sids.Should().Contain(WindowsAccountInfo.Current().Sid, "the account that runs TruckMate");
        sids.Should().NotContain("S-1-1-0", "Everyone");
        sids.Should().NotContain("S-1-5-32-545", "the broad local Users group");
        sids.Should().NotContain("S-1-5-11", "Authenticated Users");
    }

    // ---- 2 / 4: existing database, restart ------------------------------------------------------------------------

    [Fact]
    public async Task Restart_ReusesTheExistingDatabase_NeverTouchesItsFiles_AndKeepsAllData()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        var provisioner = NewProvisioner(directory);
        var first = await provisioner.EnsureDatabaseAsync(_env.ConnectionString(database));

        await using (var connection = new SqlConnection(_env.ConnectionString(database)))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Customer (Id int PRIMARY KEY, Name nvarchar(50)); INSERT INTO Customer VALUES (1, N'kept record');";
            await command.ExecuteNonQueryAsync();
        }

        var ownerBefore = File.ReadAllText(Path.Combine(directory, LocalDbDatabaseFolder.OwnerMarkerFileName));
        var createdBefore = File.GetCreationTimeUtc(first.DataFilePath);

        var second = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        second.Outcome.Should().Be(LocalDbProvisionOutcome.ReusedExisting);
        File.GetCreationTimeUtc(second.DataFilePath).Should().Be(createdBefore, "the MDF was not recreated or replaced");
        File.ReadAllText(Path.Combine(directory, LocalDbDatabaseFolder.OwnerMarkerFileName)).Should().Be(ownerBefore);

        await using var verify = new SqlConnection(_env.ConnectionString(database));
        await verify.OpenAsync();
        await using var select = verify.CreateCommand();
        select.CommandText = "SELECT Name FROM Customer WHERE Id = 1";
        (await select.ExecuteScalarAsync()).Should().Be("kept record");
    }

    [Fact]
    public async Task WhenTheInstanceLostItsRegistration_TheSameAccountsFilesAreReattached_WithTheirData()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        var provisioner = NewProvisioner(directory);
        var first = await provisioner.EnsureDatabaseAsync(_env.ConnectionString(database));

        await using (var connection = new SqlConnection(_env.ConnectionString(database)))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Weighing (Id int PRIMARY KEY, Net decimal(18,2)); INSERT INTO Weighing VALUES (7, 13000.00);";
            await command.ExecuteNonQueryAsync();
        }

        await _env.DetachAsync(database);
        (await _env.StateOfAsync(database)).Should().BeNull("the registration is gone, the files remain");

        var again = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        again.Outcome.Should().Be(LocalDbProvisionOutcome.AttachedExistingFiles);
        (await _env.StateOfAsync(database)).Should().Be("ONLINE");
        await using var verify = new SqlConnection(_env.ConnectionString(database));
        await verify.OpenAsync();
        await using var select = verify.CreateCommand();
        select.CommandText = "SELECT Net FROM Weighing WHERE Id = 7";
        Convert.ToDecimal(await select.ExecuteScalarAsync()).Should().Be(13000.00m);
        File.Exists(first.DataFilePath).Should().BeTrue();
    }

    // ---- 3 / 19: another Windows account, unknown or damaged files ------------------------------------------------

    [Fact]
    public async Task AnotherWindowsAccount_IsRefused_WhenTheDatabaseIsNotRegisteredInItsInstance_AndNothingIsCreated()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        var first = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));
        await _env.DetachAsync(database);
        var mdfHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(first.DataFilePath)));

        var attempt = () => NewProvisioner(directory, OtherAccount).EnsureDatabaseAsync(_env.ConnectionString(database));

        var exception = (await attempt.Should().ThrowAsync<LocalDbException>()).Which;
        exception.Kind.Should().Be(LocalDbFailureKind.OwnedByAnotherWindowsAccount);
        exception.Message.Should().Contain(WindowsAccountInfo.Current().Name, "the message names the account that owns the database")
            .And.Contain("No new database was created");
        (await _env.StateOfAsync(database)).Should().BeNull("no second database appeared");
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(first.DataFilePath))).Should().Be(mdfHash, "the MDF was not touched");
    }

    [Fact]
    public async Task AnotherWindowsAccount_IsRefused_EvenWhenTheDatabaseIsRegistered()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        var attempt = () => NewProvisioner(directory, OtherAccount).EnsureDatabaseAsync(_env.ConnectionString(database));

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.OwnedByAnotherWindowsAccount);
    }

    [Fact]
    public async Task ADatabaseOfTheSameNameRegisteredOutsideTheDatabaseFolder_IsNotAdoptedAndNoSecondOneIsCreated()
    {
        var database = NewDatabaseName();
        var elsewhere = _env.NewDatabaseDirectory();
        var expected = _env.NewDatabaseDirectory();
        var first = await NewProvisioner(elsewhere).EnsureDatabaseAsync(_env.ConnectionString(database));

        var attempt = () => NewProvisioner(expected).EnsureDatabaseAsync(_env.ConnectionString(database));

        var exception = (await attempt.Should().ThrowAsync<LocalDbException>()).Which;
        exception.Kind.Should().Be(LocalDbFailureKind.DatabaseRegisteredElsewhere);
        exception.Message.Should().Contain(first.DataFilePath);
        File.Exists(Path.Combine(expected, database + ".mdf")).Should().BeFalse("no second database was created");
        (await _env.ScalarAsync<int>("SELECT COUNT(*) FROM sys.databases WHERE name = @n", ("@n", database))).Should().Be(1);
    }

    [Fact]
    public async Task ExistingFilesWithoutAnOwnerMarker_AreNeverAttachedOrReplaced()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        var first = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));
        await _env.DetachAsync(database);
        File.Delete(Path.Combine(directory, LocalDbDatabaseFolder.OwnerMarkerFileName));
        var mdfHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(first.DataFilePath)));

        var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.UnknownExistingFiles);
        (await _env.StateOfAsync(database)).Should().BeNull();
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(first.DataFilePath))).Should().Be(mdfHash);
    }

    [Fact]
    public async Task DamagedDatabaseFiles_ProduceAClearError_AreNotChanged_AndNoEmptyDatabaseIsCreated()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        var first = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));
        await _env.DetachAsync(database);
        var garbage = Enumerable.Range(0, 70000).Select(i => (byte)(i % 251)).ToArray();
        File.WriteAllBytes(first.DataFilePath, garbage);

        var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        var exception = (await attempt.Should().ThrowAsync<LocalDbException>()).Which;
        exception.Kind.Should().Be(LocalDbFailureKind.FilesCannotBeAttached);
        exception.Message.Should().Contain("no new database was created");
        exception.InnerException.Should().BeOfType<SqlException>("the technical cause is kept for the log");
        File.ReadAllBytes(first.DataFilePath).Should().Equal(garbage, "the damaged file was left exactly as it was");
        (await _env.StateOfAsync(database)).Should().BeNull();
    }

    [Fact]
    public async Task ADeletedDataFile_IsNeverAnsweredWithANewEmptyDatabase()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        var first = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));
        await _env.DetachAsync(database);
        File.Delete(first.DataFilePath);
        File.Delete(first.LogFilePath);

        var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.DatabaseFilesMissing);
        (await _env.StateOfAsync(database)).Should().BeNull("no new empty database was created");
        File.Exists(first.DataFilePath).Should().BeFalse();
    }

    [Fact]
    public async Task ALogFileWithoutItsDataFile_IsRefused_AndLeftAlone()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        Directory.CreateDirectory(directory);
        var log = Path.Combine(directory, database + "_log.ldf");
        File.WriteAllText(log, "orphan");
        // This folder was not created by the provisioner, so the test account owns it already (temp folder).

        var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.OrphanLogFile);
        File.ReadAllText(log).Should().Be("orphan");
        (await _env.StateOfAsync(database)).Should().BeNull();
    }

    [Fact]
    public async Task AnOfflineDatabase_IsReportedAndNotRecreated()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        var first = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));
        SqlConnection.ClearAllPools();
        await _env.ExecuteAsync($"ALTER DATABASE [{database}] SET OFFLINE WITH ROLLBACK IMMEDIATE");
        try
        {
            var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

            var exception = (await attempt.Should().ThrowAsync<LocalDbException>()).Which;
            exception.Kind.Should().Be(LocalDbFailureKind.DatabaseNotOnline);
            exception.Message.Should().Contain("OFFLINE").And.Contain("did not change it");
        }
        finally
        {
            await _env.ExecuteAsync($"ALTER DATABASE [{database}] SET ONLINE");
        }

        File.Exists(first.DataFilePath).Should().BeTrue();
    }

    [Fact]
    public async Task AFolderThisAccountCannotWriteTo_GivesAClearErrorAndCreatesNothing()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        Directory.CreateDirectory(directory);
        var info = new DirectoryInfo(directory);
        var me = new SecurityIdentifier(WindowsAccountInfo.Current().Sid);
        var security = info.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.WriteData, AccessControlType.Deny));
        info.SetAccessControl(security);
        try
        {
            var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

            (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.FolderNotAccessible);
            (await _env.StateOfAsync(database)).Should().BeNull();
        }
        finally
        {
            security = info.GetAccessControl();
            security.RemoveAccessRule(new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.WriteData, AccessControlType.Deny));
            info.SetAccessControl(security);
        }
    }

    [Fact]
    public async Task WhenSqlServerCannotCreateTheFile_TheFailureIsClear_AndNothingIsRegistered()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory, database + ".mdf"));   // a folder squats on the data file name

        var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        var exception = (await attempt.Should().ThrowAsync<LocalDbException>()).Which;
        exception.Kind.Should().Be(LocalDbFailureKind.CreateFailed);
        exception.InnerException.Should().BeOfType<SqlException>();
        (await _env.StateOfAsync(database)).Should().BeNull();
        File.Exists(Path.Combine(directory, LocalDbDatabaseFolder.OwnerMarkerFileName)).Should().BeFalse("no owner is recorded for a database that was not created");
    }

    // ---- concurrency and identifier safety --------------------------------------------------------------------------

    [Fact]
    public async Task TwoStartsAtTheSameTime_CreateExactlyOneDatabase()
    {
        var database = NewDatabaseName();
        var directory = _env.NewDatabaseDirectory();

        var results = await Task.WhenAll(
            Task.Run(() => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database))),
            Task.Run(() => NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database))));

        results.Count(r => r.Outcome == LocalDbProvisionOutcome.Created).Should().Be(1);
        results.Count(r => r.Outcome == LocalDbProvisionOutcome.ReusedExisting).Should().Be(1);
        (await _env.ScalarAsync<int>("SELECT COUNT(*) FROM sys.databases WHERE name = @n", ("@n", database))).Should().Be(1);
    }

    [Fact]
    public async Task AFolderNameWithAnApostrophe_IsHandledSafely()
    {
        var database = NewDatabaseName();
        var directory = Path.Combine(_env.Root, "it's a 'quoted' folder", "Database");

        var result = await NewProvisioner(directory).EnsureDatabaseAsync(_env.ConnectionString(database));

        result.Outcome.Should().Be(LocalDbProvisionOutcome.Created);
        File.Exists(Path.Combine(directory, database + ".mdf")).Should().BeTrue();
    }

    [Theory]
    [InlineData("Bad]Name")]
    [InlineData("x; DROP DATABASE master")]
    [InlineData("name with space")]
    [InlineData("")]
    public async Task UnsafeDatabaseNames_AreRejectedBeforeAnythingHappens(string database)
    {
        var directory = _env.NewDatabaseDirectory();
        var cs = $@"Server=(localdb)\{_env.InstanceName};Database={database};Trusted_Connection=True";

        var attempt = () => NewProvisioner(directory).EnsureDatabaseAsync(cs);

        (await attempt.Should().ThrowAsync<LocalDbException>()).Which.Kind.Should().Be(LocalDbFailureKind.InvalidConfiguration);
        Directory.Exists(directory).Should().BeFalse();
    }
}
