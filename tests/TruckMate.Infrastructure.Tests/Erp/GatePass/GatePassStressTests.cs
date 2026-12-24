using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Reports.Services;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Erp;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Tests.Persistence.LocalDb;
using Xunit.Abstractions;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

/// <summary>
/// UAT stress run: 1000 complete weighing cycles (first weight, second weight, gross and tare sync) on a disposable LocalDB
/// database against the local mock ERP, with the production hosted worker, ERP interruptions (offline, 503, 429, busy, lost
/// answers), concurrent report / pending-list reads, and an application restart in the middle of the queued work.
/// Opt-in because it takes minutes: set TRUCKMATE_RUN_STRESS_TESTS=1. Nothing here can reach a real database or ERP.
/// </summary>
[Collection(DisposableLocalDbCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class GatePassStressTests
{
    private readonly DisposableLocalDbFixture _localDb;
    private readonly ITestOutputHelper _output;

    public GatePassStressTests(DisposableLocalDbFixture localDb, ITestOutputHelper output)
    {
        _localDb = localDb;
        _output = output;
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public ConcurrentBag<string> Errors { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
                Errors.Add(formatter(state, exception) + (exception is null ? string.Empty : " :: " + exception.GetType().Name + ": " + exception.Message));
        }
    }

    private static ErpSyncBackgroundService NewWorker(GatePassIntegrationEnvironment env, CapturingLogger<ErpSyncBackgroundService> logger) =>
        new(env.Provider.GetRequiredService<IServiceScopeFactory>(), logger, env.Provider.GetRequiredService<IWorkerHealthRegistry>());

    private async Task<int> UserSessionsAsync()
    {
        await using var connection = new SqlConnection(_localDb.ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE is_user_process = 1";
        return (int)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task ThousandWeighingCycles_WithErpInterruptions_ConcurrentReads_AndARestart_LoseNothingAndDuplicateNothing()
    {
        if (Environment.GetEnvironmentVariable("TRUCKMATE_RUN_STRESS_TESTS") != "1")
            return;   // opt-in (see the class summary)

        const int cycles = 1000;
        var total = Stopwatch.StartNew();
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(c =>
        {
            c.TimeoutSeconds = 5;
            c.Retry.PollingSeconds = 2;
            c.Retry.BaseDelaySeconds = 1;
            c.Retry.MaxDelaySeconds = 4;
            c.Retry.BusyBaseDelaySeconds = 1;
            c.Retry.BusyMaxDelaySeconds = 2;
            c.Retry.MaxAttempts = 50;
        });

        var problems = new ConcurrentBag<string>();
        for (var i = 1; i <= cycles; i++)
        {
            var dispatch = i % 5 == 0;
            env.Erp.GatePasses.Add(new FakeOdooErp.GatePassRow
            {
                Vehicle = $"WP ST-{i:D4}", GatePass = $"GP/2026/{i:D5}",
                Flow = dispatch ? "dispatch" : "collection", OperationCode = dispatch ? "outgoing" : "incoming"
            });
        }

        var processBefore = Process.GetCurrentProcess();
        processBefore.Refresh();
        GC.Collect();
        var memoryBefore = GC.GetTotalMemory(true);
        var threadsBefore = Process.GetCurrentProcess().Threads.Count;
        var maxSessions = await UserSessionsAsync();

        var workerLogger = new CapturingLogger<ErpSyncBackgroundService>();
        var worker = NewWorker(env, workerLogger);
        await worker.StartAsync(CancellationToken.None);

        using var stop = new CancellationTokenSource();
        using var chaosStop = new CancellationTokenSource();   // the ERP interruptions end some time after the restart

        // simulated time passes so that retry back-off becomes due
        var clockTask = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                env.Clock.Advance(TimeSpan.FromSeconds(3));
                await Task.Delay(300);
            }
        });

        // ERP interruptions: offline windows, 503, 429, busy and a limited number of "stored but the answer was lost"
        var lostAnswers = 0;
        var chaosTask = Task.Run(async () =>
        {
            var random = new Random(42);
            while (!chaosStop.IsCancellationRequested)
            {
                await Task.Delay(700);
                switch (random.Next(6))
                {
                    case 0:
                        env.Server.GoOffline();
                        await Task.Delay(1200);
                        env.Server.GoOnline();
                        break;
                    case 1: env.Erp.ServerErrors = 3; break;
                    case 2: env.Erp.RateLimitResponses = 2; break;
                    case 3: env.Erp.BusyResponses = 2; break;
                    case 4 when lostAnswers < 8:
                        lostAnswers++;
                        env.Erp.SlowNextGross = TimeSpan.FromSeconds(7);
                        break;
                }
            }

            env.Server.GoOnline();
        });

        // concurrent reporting / pending-list reads while everything else runs
        var reads = 0;
        var readers = Enumerable.Range(0, 3).Select(r => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await using var scope = env.Provider.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<ReportsService>()
                        .GetTransactionReportAsync(new TruckMate.Application.DTOs.Reports.TransactionReportFilter());
                    await using var context = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
                    await context.WeighTransactions.AsNoTracking().Where(x => x.Status == TransactionStatus.Pending).Take(50).ToListAsync();
                    await context.ErpSyncOutbox.AsNoTracking().Where(x => x.Status != ErpSyncStatus.Succeeded).Take(50).ToListAsync();
                    Interlocked.Increment(ref reads);
                }
                catch (Exception ex)
                {
                    problems.Add("reader " + r + ": " + ex.GetType().Name + " " + ex.Message);
                }

                await Task.Delay(100);
            }
        })).ToList();

        // the weighing operators: 8 parallel "stations" doing first weight, a pause, then second weight
        var next = 0;
        var restartedAt = 0;
        var weighIds = new ConcurrentDictionary<int, long>();
        var stations = Enumerable.Range(0, 8).Select(station => Task.Run(async () =>
        {
            while (true)
            {
                var i = Interlocked.Increment(ref next);
                if (i > cycles)
                    return;

                try
                {
                    var dispatch = i % 5 == 0;
                    var transaction = await env.CreateFirstWeightAsync(
                        $"26-{i:D5}", $"WP ST-{i:D4}", $"GP/2026/{i:D5}", gross: 9000m + (i % 500),
                        kind: dispatch ? GatePassDocumentKind.Dispatch : GatePassDocumentKind.Collection);
                    weighIds[i] = transaction.Id;
                    await Task.Delay(Random.Shared.Next(1, 15));
                    await env.CompleteSecondWeightAsync(transaction.Id, 4000m);
                }
                catch (Exception ex)
                {
                    problems.Add("cycle " + i + ": " + ex.GetType().Name + " " + ex.Message);
                }

                if (i % 100 == 0)
                    maxSessions = Math.Max(maxSessions, await UserSessionsAsync());
            }
        })).ToList();

        await Task.WhenAll(stations);
        _output.WriteLine($"all {cycles} cycles saved in {total.Elapsed.TotalSeconds:N0}s; reads so far {reads}");

        // application shutdown and restart in the middle of the queued work
        var queuedAtRestart = await env.PendingJobCountAsync();
        await worker.StopAsync(CancellationToken.None);
        worker.Dispose();
        env.Restart();
        env.LoginAs(4);
        workerLogger = new CapturingLogger<ErpSyncBackgroundService>();
        worker = NewWorker(env, workerLogger);
        await worker.StartAsync(CancellationToken.None);
        restartedAt = queuedAtRestart;

        // the interruptions go on for a while after the restart, then the ERP is stable again and the queue must drain
        await Task.Delay(20000);
        chaosStop.Cancel();
        await chaosTask;
        _output.WriteLine($"ERP stable again at {total.Elapsed.TotalSeconds:N0}s; open jobs {await env.OpenJobCountAsync()}");

        // drain: until nothing but Needs Review items (and their waiting tares) is left
        var drainDeadline = DateTime.UtcNow.AddMinutes(12);
        var open = int.MaxValue;
        while (DateTime.UtcNow < drainDeadline)
        {
            open = await env.OpenJobCountAsync();
            maxSessions = Math.Max(maxSessions, await UserSessionsAsync());
            if (open == 0)
                break;

            await Task.Delay(1000);
        }

        stop.Cancel();
        await Task.WhenAll(readers.Append(clockTask));
        await worker.StopAsync(CancellationToken.None);
        worker.Dispose();

        // ------------------------------------------------------------------ verification
        await using var context = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        var transactions = await context.WeighTransactions.AsNoTracking().Where(x => x.GatePassNumber != null).ToListAsync();
        var jobs = await context.ErpSyncOutbox.AsNoTracking().ToListAsync();

        // diagnostics first (written even when an assertion below fails)
        var histogram = string.Join(", ", jobs.GroupBy(x => x.OperationType + ":" + x.Status).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count()));
        var stuck = jobs.Where(x => x.Status is ErpSyncStatus.Pending or ErpSyncStatus.Failed or ErpSyncStatus.Processing).Take(6)
            .Select(x => $"{x.GatePassNumber}/{x.OperationType}/{x.Status} attempts={x.AttemptCount} next={(x.NextAttemptAtUtc.HasValue ? (x.NextAttemptAtUtc.Value - env.Clock.Now).TotalSeconds.ToString("N0") + "s" : "none")} err={x.LastErrorMessage}");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "consarc-stress-diag.txt"),
            "histogram: " + histogram + Environment.NewLine + "stuck: " + string.Join(Environment.NewLine + "  ", stuck) + Environment.NewLine +
            "worker errors: " + string.Join(" | ", workerLogger.Errors.Take(5)) + Environment.NewLine + "problems: " + string.Join(" | ", problems.Take(5)) + Environment.NewLine +
            "server online: " + env.Server.IsRunning + "; open=" + open);
        transactions.Should().HaveCount(cycles, "no weighing may be lost");
        transactions.Select(x => x.TransactionNumber).Distinct().Should().HaveCount(cycles, "no duplicate weighing transaction");
        transactions.Select(x => x.GatePassNumber).Distinct().Should().HaveCount(cycles);
        transactions.Should().OnlyContain(x => x.Status == TransactionStatus.Completed && x.NetWeight > 0);

        var grosses = jobs.Where(x => x.OperationType == ErpSyncOperationType.GatePassGross).ToList();
        var tares = jobs.Where(x => x.OperationType == ErpSyncOperationType.GatePassTare).ToList();
        grosses.Should().HaveCount(cycles);
        tares.Should().HaveCount(cycles);
        grosses.Select(x => x.GatePassNumber).Distinct().Should().HaveCount(cycles, "one gross job per Gate Pass");

        var synced = grosses.Count(x => x.Status == ErpSyncStatus.Succeeded);
        var review = grosses.Count(x => x.Status == ErpSyncStatus.NeedsReview);
        var other = grosses.Where(x => x.Status is not (ErpSyncStatus.Succeeded or ErpSyncStatus.NeedsReview)).ToList();
        other.Should().BeEmpty("every gross is either delivered or waiting for a person: " + string.Join(", ", other.Take(5).Select(x => x.GatePassNumber + ":" + x.Status + ":" + x.LastErrorMessage)));
        (synced + review).Should().Be(cycles);

        // no duplicate ERP weight record, ever
        env.Erp.Records.Values.GroupBy(x => x.GatePass).Should().OnlyContain(g => g.Count() == 1, "a Gate Pass never has two ERP weight records");
        env.Erp.Records.Should().HaveCount(cycles, "exactly one ERP record per Gate Pass");

        // every delivered gross is linked to its own record and its tare went to the same record
        foreach (var gross in grosses.Where(x => x.Status == ErpSyncStatus.Succeeded))
        {
            var record = env.Erp.Records.Values.Single(x => x.GatePass == gross.GatePassNumber);
            gross.ExternalRecordId.Should().Be(record.Number);
        }

        foreach (var tare in tares.Where(x => x.Status == ErpSyncStatus.Succeeded))
        {
            var record = env.Erp.Records.Values.Single(x => x.GatePass == tare.GatePassNumber);
            record.Tare.Should().Be(4000m);
            grosses.Single(x => x.GatePassNumber == tare.GatePassNumber).Status.Should().Be(ErpSyncStatus.Succeeded, "a tare is never sent before its gross is confirmed");
        }

        env.Erp.Records.Values.Count(x => x.Tare is not null).Should().Be(tares.Count(x => x.Status == ErpSyncStatus.Succeeded));
        tares.Where(x => grosses.Single(g => g.GatePassNumber == x.GatePassNumber).Status == ErpSyncStatus.NeedsReview)
            .Should().OnlyContain(x => x.Status == ErpSyncStatus.Pending, "the tare of an unconfirmed gross keeps waiting (bounded)");

        problems.Should().BeEmpty("no weighing or read may fail under load");
        workerLogger.Errors.Should().BeEmpty("the hosted worker logged no error");
        var jobErrors = jobs.Where(x => (x.LastErrorMessage ?? string.Empty).Contains("concurrency", StringComparison.OrdinalIgnoreCase)
                                        || (x.LastErrorMessage ?? string.Empty).Contains("DbContext", StringComparison.OrdinalIgnoreCase)).ToList();
        jobErrors.Should().BeEmpty("no EF Core concurrency / DbContext error was recorded on any job");

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var memoryAfter = GC.GetTotalMemory(true);
        var threadsAfter = Process.GetCurrentProcess().Threads.Count;
        var growthMb = (memoryAfter - memoryBefore) / 1024.0 / 1024.0;

        var summary =
            $"cycles={cycles}; synced gross={synced}; needs review={review} (lost answers injected={lostAnswers}); " +
            $"tares synced={tares.Count(x => x.Status == ErpSyncStatus.Succeeded)}; ERP records={env.Erp.Records.Count}; " +
            $"queued at restart={restartedAt}; open after drain={open}; background reads={reads}; max SQL user sessions={maxSessions}; " +
            $"managed memory growth={growthMb:N1} MB; threads {threadsBefore}->{threadsAfter}; elapsed={total.Elapsed.TotalSeconds:N0}s";
        _output.WriteLine(summary);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "consarc-stress-result.txt"), summary);

        open.Should().Be(0, "the queue drains (nothing but Needs Review items remain)");
        review.Should().BeLessThanOrEqualTo(lostAnswers + 5, "only lost answers may need a person");
        maxSessions.Should().BeLessThan(80, "no SQL connection exhaustion");
        growthMb.Should().BeLessThan(200, "no unbounded memory growth");
        (threadsAfter - threadsBefore).Should().BeLessThan(60, "no background task leakage");
    }
}
