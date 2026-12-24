using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using System.Net.Sockets;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Hardware.Indicator.Agent;
using TruckMate.Infrastructure.Hardware.Indicator.Reporting;
using TruckMate.Infrastructure.Hardware.Indicator.State;
using TruckMate.Infrastructure.Hardware.Indicator.Transport;

namespace TruckMate.Infrastructure.Tests.Hardware.Indicator;

/// <summary>
/// QA defect U-5: an offline / unreachable indicator must never stall startup, Reload or Reconnect.
/// </summary>
public sealed class IndicatorStartupBoundedTests
{
    private static readonly TimeSpan ShortConnectTimeout = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task StartAsync_WhenTransportConnectNeverCompletes_ReturnsWithinBoundAndStaysOffline()
    {
        using var provider = CreateServiceProvider(CreateNetworkSetting(isEnabled: true));
        var transport = new HangingTransport();
        var reporter = new RecordingErrorReporter();
        var stateStore = new IndicatorStateStore();
        var agent = new IndicatorAgent(
            stateStore,
            new RecordingResolver(transport),
            reporter,
            provider.GetRequiredService<IServiceScopeFactory>(),
            ShortConnectTimeout);
        using var cancellation = new CancellationTokenSource();

        var stopwatch = Stopwatch.StartNew();
        var startTask = agent.StartAsync(cancellation.Token);
        var completed = await Task.WhenAny(startTask, Task.Delay(TimeSpan.FromSeconds(10)));
        stopwatch.Stop();

        completed.Should().BeSameAs(startTask, "StartAsync must be bounded even if the transport never completes connecting");
        await startTask;
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));

        stateStore.CurrentConnectionState.HealthStatus.Should().BeOneOf(
            IndicatorHealthStatus.Offline,
            IndicatorHealthStatus.Reconnecting);
        stateStore.CurrentConnectionState.LastErrorMessage.Should().NotBeNullOrWhiteSpace();
        stateStore.CurrentReading.IsOnline.Should().BeFalse();
        transport.ConnectAttempts.Should().Be(1);
        reporter.ReportCount.Should().Be(0, "an unreachable indicator is an expected offline state, not a system error");

        cancellation.Cancel();
        await agent.StopAsync();
    }

    [Fact]
    public async Task StartAsync_WhenTransportConnectNeverCompletes_SupervisorKeepsRetrying()
    {
        using var provider = CreateServiceProvider(CreateNetworkSetting(isEnabled: true));
        var transport = new HangingTransport();
        var agent = new IndicatorAgent(
            new IndicatorStateStore(),
            new RecordingResolver(transport),
            new RecordingErrorReporter(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            ShortConnectTimeout);
        using var cancellation = new CancellationTokenSource();

        await agent.StartAsync(cancellation.Token);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (transport.ConnectAttempts < 2 && DateTime.UtcNow < deadline)
            await Task.Delay(50);

        transport.ConnectAttempts.Should().BeGreaterThanOrEqualTo(2);

        cancellation.Cancel();
        await agent.StopAsync();
    }

    [Fact]
    public async Task StartAsync_WhenTransportDisconnectNeverCompletes_ReturnsWithinBound()
    {
        using var provider = CreateServiceProvider(CreateNetworkSetting(isEnabled: true));
        var transport = new HangingTransport { HangDisconnect = true };
        var stateStore = new IndicatorStateStore();
        var agent = new IndicatorAgent(
            stateStore,
            new RecordingResolver(transport),
            new RecordingErrorReporter(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            ShortConnectTimeout);
        using var cancellation = new CancellationTokenSource();

        // The failed start disposes the transport through the bounded disconnect path.
        var stopwatch = Stopwatch.StartNew();
        var startTask = agent.StartAsync(cancellation.Token);
        var completed = await Task.WhenAny(startTask, Task.Delay(TimeSpan.FromSeconds(15)));
        stopwatch.Stop();

        completed.Should().BeSameAs(startTask);
        await startTask;
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        stateStore.CurrentConnectionState.HealthStatus.Should().NotBe(IndicatorHealthStatus.Online);

        cancellation.Cancel();
        await agent.StopAsync();
    }

    [Fact]
    public async Task TcpTransport_WhenAddressIsUnreachable_FailsWithinBoundAsConnectionFailure()
    {
        // 10.255.255.1 is normally non-routable: the SYN is dropped (timeout) or the network is rejected
        // immediately (SocketException). Both are connection failures and both must happen within the bound.
        await using var transport = new TcpIndicatorTransport(
            "10.255.255.1",
            4001,
            connectTimeout: ShortConnectTimeout);

        var stopwatch = Stopwatch.StartNew();
        Exception? failure = null;
        try
        {
            await transport.ConnectAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        stopwatch.Stop();

        failure.Should().NotBeNull("connecting to an unreachable endpoint must fail");
        (failure is TimeoutException or SocketException).Should().BeTrue(
            $"the agent only treats timeouts/socket errors as expected connectivity failures, but got {failure?.GetType().Name}");
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        transport.IsConnected.Should().BeFalse();
    }

    [Fact]
    public async Task TcpTransport_WhenCallerCancels_DoesNotReportTimeout()
    {
        await using var transport = new TcpIndicatorTransport(
            "10.255.255.1",
            4001,
            connectTimeout: TimeSpan.FromSeconds(30));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Exception? failure = null;
        try
        {
            await transport.ConnectAsync(cancellation.Token);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        failure.Should().NotBeNull();
        failure.Should().NotBeOfType<TimeoutException>();
        transport.IsConnected.Should().BeFalse();
    }

    private static ServiceProvider CreateServiceProvider(IndicatorSetting setting)
    {
        var services = new ServiceCollection();
        services.AddScoped<IIndicatorSettingRepository>(_ => new StubIndicatorSettingRepository(setting));
        services.AddScoped<IHardwareLogRepository, RecordingHardwareLogRepository>();
        services.AddScoped<IUnitOfWork, StubUnitOfWork>();
        return services.BuildServiceProvider();
    }

    private static IndicatorSetting CreateNetworkSetting(bool isEnabled)
    {
        return new IndicatorSetting(
            isEnabled,
            IndicatorType.AveryZm510,
            IndicatorCommunicationMode.Network,
            IndicatorProtocolProfile.Default,
            serialPortName: null,
            baudRate: null,
            parity: null,
            dataBits: null,
            stopBits: null,
            ipAddress: "127.0.0.1",
            port: 4001,
            stableHoldMilliseconds: 2000,
            readTimeoutMilliseconds: 500,
            maxReadingAgeMilliseconds: 3000,
            reconnectDelayMilliseconds: 1000,
            minAllowedWeight: 0,
            maxAllowedWeight: 60000,
            enableRawLogging: false);
    }

    /// <summary>
    /// Simulates an unreachable device: ConnectAsync never completes and ignores the cancellation token.
    /// </summary>
    private sealed class HangingTransport : IIndicatorTransport
    {
        private int _connectAttempts;

        public event EventHandler<string>? DataReceived { add { } remove { } }
        public event EventHandler<string>? StatusChanged { add { } remove { } }

        public int ConnectAttempts => Volatile.Read(ref _connectAttempts);
        public bool HangDisconnect { get; init; }
        public bool IsConnected => false;

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _connectAttempts);
            return new TaskCompletionSource().Task;
        }

        public Task DisconnectAsync(CancellationToken cancellationToken) =>
            HangDisconnect ? new TaskCompletionSource().Task : Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingResolver : IIndicatorComponentResolver
    {
        private readonly IIndicatorTransport _transport;

        public RecordingResolver(IIndicatorTransport transport)
        {
            _transport = transport;
        }

        public IIndicatorTransport CreateTransport(IndicatorSettingDto settings) => _transport;
        public IIndicatorFrameParser CreateParser(IndicatorSettingDto settings) => new StubParser();
        public IIndicatorStabilityPolicy CreateStabilityPolicy(IndicatorSettingDto settings) => new StubStabilityPolicy();
    }

    private sealed class StubParser : IIndicatorFrameParser
    {
        public string Name => nameof(StubParser);
        public IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc) => [];
        public void Reset()
        {
        }
    }

    private sealed class StubStabilityPolicy : IIndicatorStabilityPolicy
    {
        public IndicatorStableEvaluation Evaluate(IndicatorParseResult parseResult, DateTime receivedAtUtc)
        {
            throw new NotSupportedException();
        }

        public void Reset()
        {
        }
    }

    private sealed class RecordingErrorReporter : IIndicatorErrorReporter
    {
        private int _reportCount;

        public int ReportCount => Volatile.Read(ref _reportCount);

        public Task ReportAsync(
            string source,
            string category,
            string message,
            string? details,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reportCount);
            return Task.CompletedTask;
        }
    }

    private sealed class StubIndicatorSettingRepository : IIndicatorSettingRepository
    {
        private readonly IndicatorSetting _setting;

        public StubIndicatorSettingRepository(IndicatorSetting setting)
        {
            _setting = setting;
        }

        public Task<IndicatorSetting?> GetCurrentAsync(CancellationToken cancellationToken = default) => Task.FromResult<IndicatorSetting?>(_setting);
        public Task<IndicatorSetting?> GetActiveAsync(CancellationToken cancellationToken = default) => Task.FromResult<IndicatorSetting?>(_setting.IsEnabled ? _setting : null);
        public Task<IndicatorSetting?> GetByIdAsync(int id, CancellationToken cancellationToken = default) => Task.FromResult<IndicatorSetting?>(_setting);
        public Task AddAsync(IndicatorSetting setting, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveAsync(IndicatorSetting setting, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class RecordingHardwareLogRepository : IHardwareLogRepository
    {
        public Task AddAsync(HardwareLog entity, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> CountRecentFaultsAsync(DateTime sinceUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<IReadOnlyCollection<HardwareLog>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<HardwareLog>>(Array.Empty<HardwareLog>());
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);

        public async Task ExecuteInTransactionAsync(
            Func<CancellationToken, Task> operation,
            CancellationToken cancellationToken = default)
        {
            await operation(cancellationToken);
        }

        public void ClearChanges()
        {
        }
    }
}
