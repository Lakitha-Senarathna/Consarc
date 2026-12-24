using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Common;
using TruckMate.Application.DependencyInjection;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Persistence.LocalDb;
using TruckMate.Infrastructure.Persistence.Startup;

namespace TruckMate.Infrastructure.Tests.Persistence.LocalDb;

/// <summary>
/// The real start-up sequence against a disposable LocalDB instance: provision (MDF/LDF) -> EF Core migrations -> existing seeding
/// -> readiness, then a "restart" that must reuse everything and lose nothing.
/// </summary>
[Collection(DisposableLocalDbCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class LocalDbEndToEndTests
{
    private readonly DisposableLocalDbFixture _env;

    public LocalDbEndToEndTests(DisposableLocalDbFixture env)
    {
        _env = env;
    }

    private static readonly SuperAdminSettings SuperAdmin = new()
    {
        Username = "MASTERADMIN",
        PasswordHash = "$2b$12$" + new string('a', 53)   // well-formed placeholder: readiness only checks the format
    };

    private ServiceProvider BuildProvider(string database)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = _env.ConnectionString(database) })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    private LocalDbDatabaseProvisioner Provisioner(string directory) =>
        new(new LocalDbInstanceManager(new SqlLocalDbCli()), new LocalDbProvisionerOptions { DatabaseDirectory = directory });

    [Fact]
    public async Task FreshStart_Provisions_Migrates_Seeds_AndIsReady_ThenARestartKeepsEverything()
    {
        var database = "E2eTest_" + Guid.NewGuid().ToString("N")[..8];
        var directory = _env.NewDatabaseDirectory();
        var connection = _env.ConnectionString(database);

        // ---- first start --------------------------------------------------------------------------------------------
        var created = await Provisioner(directory).EnsureDatabaseAsync(connection);
        created.Outcome.Should().Be(LocalDbProvisionOutcome.Created);

        await using (var provider = BuildProvider(database))
        {
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
            (await context.Database.GetPendingMigrationsAsync()).Should().NotBeEmpty("a new database has every migration pending");

            // the planner treats a database created a moment ago as new: no backup of an empty database
            DatabaseStartupPlanner.Plan(databaseExists: created.Outcome != LocalDbProvisionOutcome.Created, pendingMigrationCount: 11)
                .RequiresBackup.Should().BeFalse();

            await context.Database.MigrateAsync();
            (await context.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        }

        await using (var provider = BuildProvider(database))
        {
            await using var seedScope = provider.CreateAsyncScope();
            var seeding = await seedScope.ServiceProvider.GetRequiredService<SettingsStartupValidationService>().ValidateAndRepairAsync();
            seeding.IsSuccess.Should().BeTrue();
            seeding.Warnings.Should().NotBeEmpty("a new database gets its explicit disabled defaults");

            await using var readinessScope = provider.CreateAsyncScope();
            (await readinessScope.ServiceProvider.GetRequiredService<StartupReadinessService>().CheckAsync(SuperAdmin))
                .Should().BeEmpty("the application can reach the login screen");

            var context = readinessScope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
            (await context.Roles.CountAsync()).Should().Be(4);
            (await context.DirectionOptions.CountAsync(x => x.IsActive)).Should().BeGreaterThan(0);
            (await context.ServiceToggles.CountAsync(x => x.IsEnabled)).Should().Be(0, "every feature starts disabled");
            (await context.ErpIntegrationProfiles.CountAsync()).Should().Be(0, "ERP synchronization is off by default: no profile exists");
            (await context.ErpSyncOutbox.CountAsync()).Should().Be(0);
        }

        // customer data entered while using the application
        await using (var connectionForData = new SqlConnection(connection))
        {
            await connectionForData.OpenAsync();
            await using var insert = connectionForData.CreateCommand();
            insert.CommandText =
                "INSERT INTO Suppliers (Name, IsActive, CreatedAtUtc, Code, ConflictStatus, IsErpManaged, NormalizedCode, Source) " +
                "VALUES (N'Kept Supplier', 1, SYSUTCDATETIME(), N'KEEP1', 0, 0, N'KEEP1', 1)";
            await insert.ExecuteNonQueryAsync();
        }

        var mdf = new FileInfo(created.DataFilePath);
        var createdUtc = mdf.CreationTimeUtc;

        // ---- restart ------------------------------------------------------------------------------------------------
        SqlConnection.ClearAllPools();
        var again = await Provisioner(directory).EnsureDatabaseAsync(connection);
        again.Outcome.Should().Be(LocalDbProvisionOutcome.ReusedExisting);
        new FileInfo(again.DataFilePath).CreationTimeUtc.Should().Be(createdUtc);

        await using (var provider = BuildProvider(database))
        {
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
            (await context.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            DatabaseStartupPlanner.Plan(databaseExists: true, pendingMigrationCount: 0).ApplyMigrations.Should().BeFalse();

            (await context.Suppliers.CountAsync(x => x.Name == "Kept Supplier")).Should().Be(1, "customer records survive a restart");
            (await scope.ServiceProvider.GetRequiredService<SettingsStartupValidationService>().ValidateAndRepairAsync())
                .Warnings.Should().BeEmpty("nothing is seeded or reset a second time");
            (await context.Roles.CountAsync()).Should().Be(4);
        }
    }
}
