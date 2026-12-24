using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.DependencyInjection;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Persistence.LocalDb;
using TruckMate.Infrastructure.Tests.Persistence.LocalDb;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

/// <summary>
/// The Gate Pass migration is additive: a database that already holds transactions and legacy ERP queue rows keeps every one of
/// them, unchanged, when the migration is applied.
/// </summary>
[Collection(DisposableLocalDbCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class GatePassMigrationTests
{
    private const string PreviousMigration = "20261109074754_AddWeighTransactionRecencyIndexes";
    private readonly DisposableLocalDbFixture _localDb;

    public GatePassMigrationTests(DisposableLocalDbFixture localDb)
    {
        _localDb = localDb;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Migration_KeepsExistingTransactionsAndLegacyErpRows_AndAllowsGatePassJobsBesideThem()
    {
        var database = "MigTest_" + Guid.NewGuid().ToString("N")[..8];
        var connectionString = _localDb.ConnectionString(database);
        await new LocalDbDatabaseProvisioner(
                new LocalDbInstanceManager(new SqlLocalDbCli()),
                new LocalDbProvisionerOptions { DatabaseDirectory = _localDb.NewDatabaseDirectory() })
            .EnsureDatabaseAsync(connectionString);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();

        // ---- the database as the previous release left it ------------------------------------------------------------
        await using (var scope = provider.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
            await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            (await context.Database.GetPendingMigrationsAsync()).Should().ContainSingle(x => x.EndsWith("AddErpGatePassIntegration"));

            var profile = ErpIntegrationProfile.Create("Legacy profile", isEnabled: false, isActive: false);
            context.ErpIntegrationProfiles.Add(profile);
            await context.SaveChangesAsync();

            await ExecuteAsync(connectionString, """
                INSERT INTO Users (Username, PasswordHash, RoleId, IsActive, CreatedAtUtc) VALUES (N'legacy-op', N'x', 4, 1, SYSUTCDATETIME());
                INSERT INTO Suppliers (Name, IsActive, CreatedAtUtc, Code, ConflictStatus, IsErpManaged, NormalizedCode, Source)
                    VALUES (N'Legacy Supplier', 1, SYSUTCDATETIME(), N'LS1', 0, 0, N'LS1', 1);
                INSERT INTO Materials (Name, MaterialType, IsActive, CreatedAtUtc, Code, ConflictStatus, IsErpManaged, NormalizedCode, Source)
                    VALUES (N'Legacy Material', N'Spice', 1, SYSUTCDATETIME(), N'LM1', 0, 0, N'LM1', 1);
                """);
            await ExecuteAsync(connectionString, """
                INSERT INTO WeighTransactions
                    (TransactionNumber, VehicleNumber, DirectionType, Status, SupplierId, MaterialId, FirstWeight, FirstWeightDateTimeUtc,
                     SecondWeight, SecondWeightDateTimeUtc, NetWeight, IsFirstWeightPrinted, IsManualEntry, OperatorId, PrintMode, CreatedAtUtc, PurchaseOrderNumber)
                SELECT N'25-00001', N'OLD-1111', 1, 2, s.Id, m.Id, 9000.00, '2026-01-05 08:00', 4000.00, '2026-01-05 09:00', 5000.00,
                       0, 0, u.Id, 1, SYSUTCDATETIME(), N'PO-LEGACY'
                FROM Suppliers s, Materials m, Users u
                WHERE s.Name = N'Legacy Supplier' AND m.Name = N'Legacy Material' AND u.Username = N'legacy-op';
                """);
            await ExecuteAsync(connectionString, $$"""
                INSERT INTO ErpSyncOutbox
                    (WeighTransactionId, TransactionNumber, ErpIntegrationProfileId, OperationType, Status, AttemptCount, MaxRetryCount,
                     ExternalReference, PayloadSnapshot, PayloadHash, CanonicalTransactionSnapshotJson, ProfileSnapshotJson, ManualRetryCount, CreatedAtUtc)
                SELECT t.Id, N'25-00001', {{profile.Id}}, 1, 5, 5, 4, N'TRUCKMATE-LEGACY-1', N'{}', N'H', N'{}', N'{}', 0, SYSUTCDATETIME()
                FROM WeighTransactions t WHERE t.TransactionNumber = N'25-00001';
                """);
        }

        // ---- the Gate Pass migration ---------------------------------------------------------------------------------
        await using (var scope = provider.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
            await context.Database.MigrateAsync();
            (await context.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();

            var transaction = await context.WeighTransactions.AsNoTracking().SingleAsync(x => x.TransactionNumber == "25-00001");
            transaction.VehicleNumber.Should().Be("OLD-1111");
            transaction.FirstWeight.Should().Be(9000m);
            transaction.SecondWeight.Should().Be(4000m);
            transaction.NetWeight.Should().Be(5000m);
            transaction.PurchaseOrderNumber.Should().Be("PO-LEGACY");
            transaction.Status.Should().Be(TransactionStatus.Completed);
            transaction.GatePassNumber.Should().BeNull();
            transaction.ErpRecordNumber.Should().BeNull();
            transaction.HasGatePass.Should().BeFalse();

            var legacy = await context.ErpSyncOutbox.AsNoTracking().SingleAsync(x => x.ExternalReference == "TRUCKMATE-LEGACY-1");
            legacy.ErpIntegrationProfileId.Should().NotBeNull();
            legacy.OperationType.Should().Be(ErpSyncOperationType.CompletedWeighTransaction);
            legacy.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
            legacy.AttemptCount.Should().Be(5);
            legacy.GatePassNumber.Should().BeNull();

            (await context.ErpGatePassSettings.CountAsync()).Should().Be(0, "the integration stays disabled until configured");

            // a Gate Pass job can now be stored next to the legacy row for the same transaction
            var tracked = await context.WeighTransactions.FirstAsync(x => x.TransactionNumber == "25-00001");
            context.ErpSyncOutbox.Add(ErpSyncOutbox.CreateGatePassJob(
                tracked.Id, tracked.TransactionNumber, ErpSyncOperationType.GatePassGross, "GP/1", 1, 11, "{\"a\":1}", "{}", "{}",
                DateTime.Now, "TRUCKMATE-GP-1"));
            await context.SaveChangesAsync();
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<IErpSyncOutboxRepository>();

            // the legacy worker query never returns a Gate Pass job, and the Gate Pass query never returns a legacy one
            (await outbox.GetNextEligibleAsync(DateTime.Now.AddDays(1))).Should().BeNull("the legacy row is PermanentlyFailed");
            var next = await outbox.GetNextEligibleGatePassAsync(DateTime.Now.AddDays(1));
            next.Should().NotBeNull();
            next!.OperationType.Should().Be(ErpSyncOperationType.GatePassGross);
        }
    }
}
