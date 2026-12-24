using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Sockets;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Hardware.Indicator.Agent;
using TruckMate.Infrastructure.Hardware.Indicator.Reporting;
using TruckMate.Infrastructure.Hardware.Indicator.State;

namespace TruckMate.Infrastructure.Tests.Hardware.Indicator;

public sealed class IndicatorAgentReliabilityTests
{
    [Fact]
    public async Task StartAsync_WhenTcpConnectionIsRefused_StaysOfflineWithoutReportingSystemErrorOrTightRetry()
    {
        var setting = CreateNetworkSetting(isEnabled: true);
        using var provider = CreateServiceProvider(setting);
        var transport = new ConnectionRefusedTransport();
        var resolver = new RecordingResolver(transport);
        var reporter = new RecordingErrorReporter();
        var stateStore = new IndicatorStateStore();
        var agent = new IndicatorAgent(
            stateStore,
            resolver,
            reporter,
            provider.GetRequiredService<IServiceScopeFactory>());
        using var cancellation = new CancellationTokenSource();

        await agent.StartAsync(cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        stateStore.CurrentConnectionState.HealthStatus.Should().BeOneOf(
            IndicatorHealthStatus.Offline,
            IndicatorHealthStatus.Reconnecting);
        transport.ConnectAttempts.Should().Be(1);
        reporter.ReportCount.Should().Be(0);

        cancellation.Cancel();
        await agent.StopAsync();
    }

    [Fact]
    public async Task StartAsync_WhenUnexpectedTransportFailureOccurs_RemainsReportable()
    {
        var setting = CreateNetworkSetting(isEnabled: true);
        using var provider = CreateServiceProvider(setting);
        var resolver = new RecordingResolver(new UnexpectedFailureTransport());
        var reporter = new RecordingErrorReporter();
        var agent = new IndicatorAgent(
            new IndicatorStateStore(),
            resolver,
            reporter,
            provider.GetRequiredService<IServiceScopeFactory>());
        using var cancellation = new CancellationTokenSource();

        await agent.StartAsync(cancellation.Token);

        reporter.ReportCount.Should().Be(1);

        cancellation.Cancel();
        await agent.StopAsync();
    }

    [Fact]
    public async Task StartAsync_WhenIndicatorIsDisabled_DoesNotCreateTransport()
    {
        var setting = CreateNetworkSetting(isEnabled: false);
        using var provider = CreateServiceProvider(setting);
        var resolver = new RecordingResolver(new ConnectionRefusedTransport());
        var reporter = new RecordingErrorReporter();
        var stateStore = new IndicatorStateStore();
        var agent = new IndicatorAgent(
            stateStore,
            resolver,
            reporter,
            provider.GetRequiredService<IServiceScopeFactory>());

        await agent.StartAsync();

        resolver.TransportCreateCount.Should().Be(0);
        stateStore.CurrentConnectionState.HealthStatus.Should().Be(IndicatorHealthStatus.Offline);
        stateStore.CurrentConnectionState.StatusMessage.Should().Be("Indicator disabled.");
        reporter.ReportCount.Should().Be(0);

        await agent.StopAsync();
    }

    [Fact]
    public async Task ErrorReporter_WhenSameUnexpectedErrorRepeats_PersistsOnlyOnceWithinThrottleWindow()
    {
        var exceptionLogger = new RecordingExceptionLogger();
        var services = new ServiceCollection();
        services.AddScoped<IExceptionLogger>(_ => exceptionLogger);
        using var provider = services.BuildServiceProvider();
        var reporter = new IndicatorErrorReporter(provider.GetRequiredService<IServiceScopeFactory>());

        await reporter.ReportAsync("IndicatorAgent", "Indicator.Parse", "Unexpected parser failure.", "details");
        await reporter.ReportAsync("IndicatorAgent", "Indicator.Parse", "Unexpected parser failure.", "details");

        exceptionLogger.LogCount.Should().Be(1);
    }

    [Fact]
    public async Task Zm510TcpFrames_WithoutUnit_UpdateTheCurrentWeight_EvenWhenFragmentedOrBatched()
    {
        var setting = CreateNetworkSetting(isEnabled: true);
        using var provider = CreateServiceProvider(setting);
        var transport = new ScriptedTransport();
        var resolver = new Zm510Resolver(transport);
        var stateStore = new IndicatorStateStore();
        var agent = new IndicatorAgent(
            stateStore,
            resolver,
            new RecordingErrorReporter(),
            provider.GetRequiredService<IServiceScopeFactory>());
        using var cancellation = new CancellationTokenSource();

        await agent.StartAsync(cancellation.Token);

        // the client's frames: connect works, weight must follow
        transport.Emit("S    00\r\nS    00\r\n");
        await WaitForWeightAsync(stateStore, 0m);

        transport.Emit("S    50\r\n");
        await WaitForWeightAsync(stateStore, 50m);

        // fragmented across TCP reads
        transport.Emit("S   48");
        transport.Emit("20\r");
        transport.Emit("\n");
        await WaitForWeightAsync(stateStore, 4820m);

        // several frames in one read: the last one wins
        transport.Emit("S    500\r\nS      12340\r\n");
        await WaitForWeightAsync(stateStore, 12340m);

        stateStore.CurrentReading.Unit.Should().Be("kg");
        stateStore.CurrentReading.IsOnline.Should().BeTrue();

        cancellation.Cancel();
        await agent.StopAsync();
    }

    private static async Task WaitForWeightAsync(IndicatorStateStore stateStore, decimal expected)
    {
        for (var i = 0; i < 100; i++)
        {
            if (stateStore.CurrentReading.Weight == expected)
                return;

            await Task.Delay(20);
        }

        stateStore.CurrentReading.Weight.Should().Be(expected);
    }

    private sealed class ScriptedTransport : IIndicatorTransport
    {
        public event EventHandler<string>? DataReceived;
        public event EventHandler<string>? StatusChanged { add { } remove { } }

        public bool IsConnected => true;

        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void Emit(string chunk) => DataReceived?.Invoke(this, chunk);
    }

    private sealed class Zm510Resolver : IIndicatorComponentResolver
    {
        private readonly IIndicatorTransport _transport;

        public Zm510Resolver(IIndicatorTransport transport)
        {
            _transport = transport;
        }

        public IIndicatorTransport CreateTransport(IndicatorSettingDto settings) => _transport;

        public IIndicatorFrameParser CreateParser(IndicatorSettingDto settings) =>
            new TruckMate.Infrastructure.Hardware.Indicator.Parsers.Zm510FrameParser();

        public IIndicatorStabilityPolicy CreateStabilityPolicy(IndicatorSettingDto settings) =>
            new TruckMate.Infrastructure.Hardware.Indicator.Policies.NoStableGatePolicy();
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

    private sealed class ConnectionRefusedTransport : IIndicatorTransport
    {
        public event EventHandler<string>? DataReceived { add { } remove { } }
        public event EventHandler<string>? StatusChanged { add { } remove { } }

        public int ConnectAttempts { get; private set; }
        public bool IsConnected => false;

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            ConnectAttempts++;
            throw new SocketException((int)SocketError.ConnectionRefused);
        }

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class UnexpectedFailureTransport : IIndicatorTransport
    {
        public event EventHandler<string>? DataReceived { add { } remove { } }
        public event EventHandler<string>? StatusChanged { add { } remove { } }

        public bool IsConnected => false;

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Unexpected transport state.");
        }

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingResolver : IIndicatorComponentResolver
    {
        private readonly IIndicatorTransport _transport;

        public RecordingResolver(IIndicatorTransport transport)
        {
            _transport = transport;
        }

        public int TransportCreateCount { get; private set; }

        public IIndicatorTransport CreateTransport(IndicatorSettingDto settings)
        {
            TransportCreateCount++;
            return _transport;
        }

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
        public int ReportCount { get; private set; }

        public Task ReportAsync(
            string source,
            string category,
            string message,
            string? details,
            CancellationToken cancellationToken = default)
        {
            ReportCount++;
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

    private sealed class RecordingExceptionLogger : IExceptionLogger
    {
        public int LogCount { get; private set; }

        public Task LogAsync(
            Exception exception,
            string title,
            string? source = null,
            CancellationToken cancellationToken = default)
        {
            LogCount++;
            return Task.CompletedTask;
        }

        public Task LogAsync(
            Exception exception,
            string title,
            string? source,
            ExceptionLogContext context,
            CancellationToken cancellationToken = default)
        {
            LogCount++;
            return Task.CompletedTask;
        }
    }
}
