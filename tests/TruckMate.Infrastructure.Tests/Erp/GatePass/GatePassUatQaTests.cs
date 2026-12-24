using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Tests.Persistence.LocalDb;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

/// <summary>
/// UAT QA additions for the ERP retry matrix: HTTP 429 and "the application was closed in the middle of a synchronization".
/// Disposable LocalDB and a local mock ERP only.
/// </summary>
[Collection(DisposableLocalDbCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class GatePassUatQaTests
{
    private const string Vehicle = "WP CA-1234";
    private readonly DisposableLocalDbFixture _localDb;

    public GatePassUatQaTests(DisposableLocalDbFixture localDb)
    {
        _localDb = localDb;
    }

    private static FakeOdooErp.GatePassRow Collection() => new() { Vehicle = Vehicle, GatePass = "GP/2026/00012" };

    private static FakeOdooErp.GatePassRow Dispatch() =>
        new() { Vehicle = Vehicle, GatePass = "GP/2026/00046", Flow = "dispatch", OperationCode = "outgoing", Partner = "Customer One", Material = "Pepper" };

    /// <summary>The production hosted worker, started like the application does, until <paramref name="done"/> or the timeout.</summary>
    private static async Task RunHostedWorkerAsync(GatePassIntegrationEnvironment env, Func<Task<bool>> done, int seconds = 30)
    {
        using var worker = new TruckMate.Infrastructure.Erp.ErpSyncBackgroundService(
            env.Provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TruckMate.Infrastructure.Erp.ErpSyncBackgroundService>.Instance,
            env.Provider.GetRequiredService<TruckMate.Application.Abstractions.System.IWorkerHealthRegistry>());
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline && !await done())
                await Task.Delay(250);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>The worker claimed the job (Processing) and the application was closed before the answer was recorded.</summary>
    private static async Task ClaimAndCrashAsync(GatePassIntegrationEnvironment env)
    {
        await using var scope = env.Provider.CreateAsyncScope();
        var work = await scope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>().ClaimNextAsync(CancellationToken.None);
        work.Should().NotBeNull("the job was due");
    }

    [Theory]
    [InlineData("WPCA1234")]
    [InlineData("wp ca-1234")]
    [InlineData("WP-CA-1234")]
    [InlineData(" WP CA 1234 ")]
    [InlineData("wp.ca_1234")]
    public async Task APendingTransaction_IsFoundUnderAnyWritingOfTheSameRegistration_AndNeverStartedTwice(string typed)
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        await env.CreateFirstWeightAsync("26-00080", "WPCA1234", "GP/2026/00012", queueGross: false);   // stored as the first weight was typed

        await using var scope = env.Provider.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<TruckMate.Application.Abstractions.Persistence.IWeighTransactionRepository>();

        (await repository.GetPendingByVehicleNumberAsync(typed))!.TransactionNumber.Should().Be("26-00080");
        (await repository.GetPendingListByVehicleNumberAsync(typed)).Should().ContainSingle();
        (await repository.HasPendingTransactionAsync(typed)).Should().BeTrue("a second First Weight for the same truck must be refused");
    }

    [Theory]
    [InlineData("WPCA12345")]
    [InlineData("WPCA123")]
    [InlineData("WP CB-1234")]
    public async Task ADifferentRegistration_NeverFindsSomeoneElsesPendingTransaction(string typed)
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        await env.CreateFirstWeightAsync("26-00081", "WP CA-1234", "GP/2026/00012", queueGross: false);

        await using var scope = env.Provider.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<TruckMate.Application.Abstractions.Persistence.IWeighTransactionRepository>();

        (await repository.GetPendingByVehicleNumberAsync(typed)).Should().BeNull();
        (await repository.GetPendingListByVehicleNumberAsync(typed)).Should().BeEmpty();
        (await repository.HasPendingTransactionAsync(typed)).Should().BeFalse();
    }
    [Fact]
    public async Task Http429_IsRetriedWithBackoff_AndNeverCreatesTwoRecords()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection());
        env.Erp.RateLimitResponses = 2;
        var transaction = await env.CreateFirstWeightAsync("26-00070", Vehicle, "GP/2026/00012");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry, "429 is a transient refusal");
        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(ErpSyncStatus.Failed);
        job.NextAttemptAtUtc.Should().BeAfter(env.Clock.Now, "the retry waits");

        for (var i = 0; i < 4; i++)
        {
            env.Clock.Advance(TimeSpan.FromMinutes(40));
            await env.RunWorkerOnceAsync();
        }

        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
        env.Erp.Records.Should().HaveCount(1);
        env.Erp.PostsAccepted.Should().Be(1);
    }

    [Fact]
    public async Task ApplicationClosedDuringACollectionGross_TheErpHadStoredIt_AfterRestartTheJobNeedsReview_NoSecondPost()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection());
        var transaction = await env.CreateFirstWeightAsync("26-00071", Vehicle, "GP/2026/00012");

        await ClaimAndCrashAsync(env);
        // the POST had reached the ERP before the application was closed
        env.Erp.Records["WR/2026/00099"] = new FakeOdooErp.RecordRow { Number = "WR/2026/00099", GatePass = "GP/2026/00012", Gross = 9000m, State = "gross_done" };

        env.Restart();
        env.LoginAs(4);
        env.Clock.Advance(TimeSpan.FromMinutes(10));   // past the stale-processing recovery time
        await RunHostedWorkerAsync(env, async () => (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status == ErpSyncStatus.NeedsReview);

        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(ErpSyncStatus.NeedsReview, "the outcome of the interrupted attempt cannot be confirmed safely");
        env.Server.Posts.Should().BeEmpty("nothing was sent again");
        env.Erp.Records.Should().HaveCount(1);
        (await env.TransactionAsync(transaction.Id)).FirstWeight.Should().Be(9000m, "the local weighing is untouched");
    }

    [Fact]
    public async Task ApplicationClosedDuringACollectionGross_TheErpNeverReceivedIt_AfterRestartItIsDeliveredExactlyOnce()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection());
        var transaction = await env.CreateFirstWeightAsync("26-00072", Vehicle, "GP/2026/00012");

        await ClaimAndCrashAsync(env);
        env.Restart();
        env.LoginAs(4);
        env.Clock.Advance(TimeSpan.FromMinutes(10));
        await RunHostedWorkerAsync(env, async () => (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status == ErpSyncStatus.Succeeded);

        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
        env.Server.Posts.Should().ContainSingle();
        env.Erp.Records.Should().HaveCount(1);
        env.Erp.LookupQueries.Should().Contain("gate_pass_no=GP/2026/00012", "the restart reconciled before sending");
    }

    [Fact]
    public async Task ApplicationClosedDuringADispatchGross_TheErpHadStoredIt_TheRepeatIsAnIdempotentSuccess()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Dispatch());
        var transaction = await env.CreateFirstWeightAsync(
            "26-00073", Vehicle, "GP/2026/00046", gross: 12700.5m, kind: GatePassDocumentKind.Dispatch);

        await ClaimAndCrashAsync(env);
        env.Erp.Records["WB/2026/00099"] = new FakeOdooErp.RecordRow { Number = "WB/2026/00099", GatePass = "GP/2026/00046", Gross = 12700.5m, State = "first_done" };

        env.Restart();
        env.LoginAs(4);
        env.Clock.Advance(TimeSpan.FromMinutes(10));
        await RunHostedWorkerAsync(env, async () => (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status == ErpSyncStatus.Succeeded);

        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
        env.Erp.Records.Should().HaveCount(1, "the documented idempotent replay created nothing new");
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).ExternalRecordId.Should().Be("WB/2026/00099");
    }

    [Fact]
    public async Task TareSavedWhileTheGrossIsStillPending_WaitsForTheGross_AndThenGoesToTheSameRecord()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection());
        env.Server.GoOffline();
        var transaction = await env.CreateFirstWeightAsync("26-00074", Vehicle, "GP/2026/00012");
        await env.CompleteSecondWeightAsync(transaction.Id, 4000m);   // the weighing is complete locally while the ERP is unreachable

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassTare)).Status.Should().Be(ErpSyncStatus.Pending, "the tare never goes first");
        (await env.TransactionAsync(transaction.Id)).Status.Should().Be(TransactionStatus.Completed);

        env.Server.GoOnline();
        env.Clock.Advance(TimeSpan.FromMinutes(40));
        await env.RunWorkerUntilIdleAsync();

        env.Server.Posts.Select(x => x.Path).Should().Equal("/api/weighbridge/v1/weight/gross", "/api/weighbridge/v1/weight/tare");
        env.Erp.Records.Values.Single().Tare.Should().Be(4000m);
    }
}
