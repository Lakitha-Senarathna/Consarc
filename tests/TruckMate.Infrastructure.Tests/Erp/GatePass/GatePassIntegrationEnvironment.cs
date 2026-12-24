using System.Runtime.Versioning;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DependencyInjection;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Persistence.LocalDb;
using TruckMate.Infrastructure.Tests.Persistence.LocalDb;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

internal sealed class AdjustableClock : IDateTimeProvider
{
    public AdjustableClock(DateTime now) => Now = now;

    public DateTime Now { get; set; }

    public DateTime UtcNow => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>
/// One migrated database on the disposable LocalDB instance, shared by the Gate Pass integration tests (they run one after the
/// other and clear the data they create). Never touches any real database: the instance name carries the test prefix.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class GatePassIntegrationEnvironment : IAsyncDisposable
{
    private static readonly SemaphoreSlim DatabaseGate = new(1, 1);
    private static string? _database;
    private static string? _instance;

    private readonly DisposableLocalDbFixture _localDb;

    public ServiceProvider Provider { get; private set; } = null!;
    public AdjustableClock Clock { get; }
    public MockErpServer Server { get; }
    public FakeOdooErp Erp { get; }
    public int OperatorId { get; private set; }
    public int SupplierId { get; private set; }
    public int MaterialId { get; private set; }

    private GatePassIntegrationEnvironment(DisposableLocalDbFixture localDb, AdjustableClock clock, MockErpServer server, FakeOdooErp erp)
    {
        _localDb = localDb;
        Clock = clock;
        Server = server;
        Erp = erp;
    }

    public static async Task<GatePassIntegrationEnvironment> CreateAsync(DisposableLocalDbFixture localDb)
    {
        await EnsureDatabaseAsync(localDb);

        var erp = new FakeOdooErp();
        var server = MockErpServer.Start();
        server.Handler = erp.Handle;
        var environment = new GatePassIntegrationEnvironment(localDb, new AdjustableClock(DateTime.Now), server, erp);
        await environment.ResetAsync();
        environment.Provider = environment.BuildProvider();
        await environment.SeedMasterDataAsync();
        return environment;
    }

    private static async Task EnsureDatabaseAsync(DisposableLocalDbFixture localDb)
    {
        await DatabaseGate.WaitAsync();
        try
        {
            if (_database is not null && _instance == localDb.InstanceName)
                return;

            _database = "GatePassTest_" + Guid.NewGuid().ToString("N")[..8];
            _instance = localDb.InstanceName;
            var provisioner = new LocalDbDatabaseProvisioner(
                new LocalDbInstanceManager(new SqlLocalDbCli()),
                new LocalDbProvisionerOptions { DatabaseDirectory = localDb.NewDatabaseDirectory() });
            await provisioner.EnsureDatabaseAsync(localDb.ConnectionString(_database));

            await using var provider = BuildProvider(localDb, _database, new AdjustableClock(DateTime.Now));
            await using var scope = provider.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TruckMateDbContext>().Database.MigrateAsync();
        }
        finally
        {
            DatabaseGate.Release();
        }
    }

    private ServiceProvider BuildProvider() => BuildProvider(_localDb, _database!, Clock);

    private static ServiceProvider BuildProvider(DisposableLocalDbFixture localDb, string database, AdjustableClock clock)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = localDb.ConnectionString(database) })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);
        services.AddSingleton<IDateTimeProvider>(clock);
        return services.BuildServiceProvider();
    }

    /// <summary>A second application instance on the same database ("after a restart").</summary>
    public ServiceProvider Restart()
    {
        Provider.Dispose();
        Provider = BuildProvider();
        return Provider;
    }

    public void LoginAs(int roleId, string username = "tester")
    {
        Provider.GetRequiredService<IUserContext>().SetCurrentUser(new CurrentUser
        {
            UserId = roleId == 1 ? 0 : OperatorId,
            Username = username,
            RoleId = roleId,
            IsAuthenticated = true
        });
    }

    private async Task ResetAsync()
    {
        await using var connection = new SqlConnection(_localDb.ConnectionString(_database!));
        await connection.OpenAsync();
        foreach (var table in new[]
                 {
                     "ErpSyncAttemptHistories", "ErpSyncOutbox", "AuditTrails", "WeighTransactionBagDetails", "TransactionRemarks",
                     "WeighTransactions", "ErpGatePassSettings"
                 })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"IF OBJECT_ID(N'dbo.{table}') IS NOT NULL DELETE FROM dbo.{table};";
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task SeedMasterDataAsync()
    {
        await using var connection = new SqlConnection(_localDb.ConnectionString(_database!));
        await connection.OpenAsync();

        OperatorId = await EnsureAsync(
            connection, "SELECT Id FROM Users WHERE Username = N'gp-operator'",
            "INSERT INTO Users (Username, PasswordHash, RoleId, IsActive, CreatedAtUtc) " +
            "VALUES (N'gp-operator', N'x', 4, 1, SYSUTCDATETIME())");
        SupplierId = await EnsureAsync(
            connection, "SELECT Id FROM Suppliers WHERE Name = N'ABC Traders'",
            "INSERT INTO Suppliers (Name, IsActive, CreatedAtUtc, Code, ConflictStatus, IsErpManaged, NormalizedCode, Source) " +
            "VALUES (N'ABC Traders', 1, SYSUTCDATETIME(), N'GPS1', 0, 0, N'GPS1', 1)");
        MaterialId = await EnsureAsync(
            connection, "SELECT Id FROM Materials WHERE Name = N'Cinnamon'",
            "INSERT INTO Materials (Name, MaterialType, IsActive, CreatedAtUtc, Code, ConflictStatus, IsErpManaged, NormalizedCode, Source) " +
            "VALUES (N'Cinnamon', N'Spice', 1, SYSUTCDATETIME(), N'GPM1', 0, 0, N'GPM1', 1)");
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task<int> EnsureAsync(SqlConnection connection, string select, string insert)
    {
        var existing = await ScalarAsync(connection, select);
        if (existing is not null)
            return (int)existing;

        await using var command = connection.CreateCommand();
        command.CommandText = insert + "; SELECT CAST(SCOPE_IDENTITY() AS int);";
        return (int)(await command.ExecuteScalarAsync())!;
    }

    // ---------------------------------------------------------------- configuration

    public async Task EnableErpAsync(Action<GatePassConfiguration>? adjust = null, string? apiKey = null)
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Retry.BaseDelaySeconds = 30;
        configuration.Retry.PollingSeconds = 2;
        adjust?.Invoke(configuration);

        LoginAs(roleId: 1, "superadmin");
        await using var scope = Provider.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();
        var result = await settings.SaveAsync(new GatePassSettingsSaveRequest
        {
            IsEnabled = true,
            BaseUrl = Server.BaseUrl,
            NewApiKey = apiKey ?? Erp.ApiKey,
            Configuration = configuration
        });
        if (!result.IsSuccess)
            throw new InvalidOperationException("ERP settings could not be saved: " + result.Error);

        LoginAs(roleId: 4, "operator");
    }

    // ---------------------------------------------------------------- transactions and jobs

    public async Task<WeighTransaction> CreateFirstWeightAsync(
        string transactionNumber,
        string vehicle,
        string gatePass,
        decimal gross = 9000m,
        string kind = GatePassDocumentKind.Collection,
        bool queueGross = true,
        string? erpRecordNumber = null,
        string supplierSnapshot = "ABC Traders",
        string materialSnapshot = "Cinnamon")
    {
        await using var scope = Provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var sync = scope.ServiceProvider.GetRequiredService<IGatePassSyncService>();

        var transaction = WeighTransaction.CreateFirstWeight(
            transactionNumber, vehicle, kind == GatePassDocumentKind.Dispatch ? DirectionType.GD : DirectionType.GR,
            SupplierId, MaterialId, null, null, "K. Perera", gross, false, OperatorId, null, TicketPrintMode.Split, Clock.Now);
        transaction.AttachGatePass(gatePass, kind, kind.ToLowerInvariant(), null, erpRecordNumber, null);
        transaction.SetPartySnapshots(supplierSnapshot, materialSnapshot);

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            context.WeighTransactions.Add(transaction);
            await unitOfWork.SaveChangesAsync(token);
            if (queueGross)
                await sync.QueueGrossAsync(transaction, token);
        });
        return transaction;
    }

    public async Task CompleteSecondWeightAsync(long transactionId, decimal tare)
    {
        // The worker may record the ERP record number on this very row a moment earlier (a normal optimistic-concurrency
        // conflict). The application answers it with "refreshed, try again"; the test does the same, re-reading the row.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await CompleteSecondWeightOnceAsync(transactionId, tare);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 5)
            {
                await Task.Delay(100);
            }
        }
    }

    private async Task CompleteSecondWeightOnceAsync(long transactionId, decimal tare)
    {
        await using var scope = Provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var sync = scope.ServiceProvider.GetRequiredService<IGatePassSyncService>();

        var transaction = await context.WeighTransactions.FirstAsync(x => x.Id == transactionId);
        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            transaction.CompleteSecondWeight(tare, OperatorId, null, Clock.Now);
            await sync.QueueTareAsync(transaction, token);
        });
    }

    public async Task<ErpSyncOutbox> JobAsync(long transactionId, ErpSyncOperationType type)
    {
        await using var context = await Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        return await context.ErpSyncOutbox.AsNoTracking().FirstAsync(x => x.WeighTransactionId == transactionId && x.OperationType == type);
    }

    public async Task<WeighTransaction> TransactionAsync(long id)
    {
        await using var context = await Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        return await context.WeighTransactions.AsNoTracking().FirstAsync(x => x.Id == id);
    }

    /// <summary>One pass of the worker: claim, send, record. Null when nothing was due.</summary>
    public async Task<GatePassAttemptKind?> RunWorkerOnceAsync(CancellationToken cancellationToken = default)
    {
        GatePassSendWork? work;
        await using (var claimScope = Provider.CreateAsyncScope())
            work = await claimScope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>().ClaimNextAsync(cancellationToken);

        if (work is null)
            return null;

        GatePassAttemptResult result;
        await using (var sendScope = Provider.CreateAsyncScope())
            result = await sendScope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>().ExecuteAsync(work, cancellationToken);

        await using (var completeScope = Provider.CreateAsyncScope())
            await completeScope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>().CompleteAsync(work, result, cancellationToken);

        return result.Kind;
    }

    public async Task<List<GatePassAttemptKind>> RunWorkerUntilIdleAsync(int maxPasses = 20)
    {
        var kinds = new List<GatePassAttemptKind>();
        for (var i = 0; i < maxPasses; i++)
        {
            var kind = await RunWorkerOnceAsync();
            if (kind is null)
                break;

            kinds.Add(kind.Value);
        }

        return kinds;
    }

    /// <summary>Jobs that still have to be sent (Pending / Processing / Failed), whatever they wait for.</summary>
    public async Task<int> PendingJobCountAsync()
    {
        await using var context = await Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        return await context.ErpSyncOutbox.AsNoTracking()
            .CountAsync(x => x.Status == ErpSyncStatus.Pending || x.Status == ErpSyncStatus.Processing || x.Status == ErpSyncStatus.Failed);
    }

    /// <summary>
    /// Jobs the worker can still make progress on: not finished, and not a tare waiting behind a gross that needs a person
    /// (that tare is deliberately held).
    /// </summary>
    public async Task<int> OpenJobCountAsync()
    {
        await using var context = await Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        var jobs = await context.ErpSyncOutbox.AsNoTracking().Select(x => new { x.GatePassNumber, x.OperationType, x.Status }).ToListAsync();
        var held = jobs.Where(x => x.OperationType == ErpSyncOperationType.GatePassGross && x.Status == ErpSyncStatus.NeedsReview)
            .Select(x => x.GatePassNumber).ToHashSet();
        return jobs.Count(x =>
            (x.Status == ErpSyncStatus.Pending || x.Status == ErpSyncStatus.Processing || x.Status == ErpSyncStatus.Failed) &&
            !(x.OperationType == ErpSyncOperationType.GatePassTare && held.Contains(x.GatePassNumber)));
    }

    public async ValueTask DisposeAsync()
    {
        Server.Dispose();
        await Provider.DisposeAsync();
        SqlConnection.ClearAllPools();
    }
}
