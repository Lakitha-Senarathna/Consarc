using System.Runtime.CompilerServices;
using FluentAssertions;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Features.Hardware.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Hardware.Lights;
using TruckMate.Infrastructure.Hardware.Indicator.State;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Operator;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Tests;

public sealed class TrafficLightIntegrationTests
{
    private sealed class FakeTrafficLightService : ITrafficLightService
    {
        private EventHandler<TrafficLightStatus>? _statusChanged;
        public List<TrafficLightSignalState> SentSignals { get; } = new();
        public List<TrafficLightSettings> AppliedSettings { get; } = new();
        public IReadOnlyList<string> Ports { get; set; } = new[] { "COM3", "COM4" };
        public TrafficLightStatus Status { get; private set; } = TrafficLightStatus.Initial;

        public event EventHandler<TrafficLightStatus>? StatusChanged
        {
            add => _statusChanged += value;
            remove => _statusChanged -= value;
        }

        public IReadOnlyList<string> GetAvailablePorts() => Ports;
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ApplyConfigurationAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default)
        {
            AppliedSettings.Add(settings);
            SetStatus(new TrafficLightStatus
            {
                ConnectionState = settings.IsEnabled ? TrafficLightConnectionState.Connected : TrafficLightConnectionState.Disabled,
                ActiveSignal = TrafficLightSignalState.Unknown,
                PortName = settings.PortName,
                BaudRate = settings.BaudRate
            });
            return Task.CompletedTask;
        }

        public Task<TrafficLightCommandResult> ConnectAsync(
            string portName,
            int baudRate = TrafficLightSettings.DefaultBaudRate,
            CancellationToken cancellationToken = default)
        {
            SetStatus(Status with
            {
                ConnectionState = TrafficLightConnectionState.Connected,
                PortName = portName,
                BaudRate = baudRate,
                LastError = null
            });
            return Task.FromResult(new TrafficLightCommandResult(true, $"Connected to {portName}.", Status));
        }

        public Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            SetStatus(Status with { ConnectionState = TrafficLightConnectionState.Disconnected });
            return Task.CompletedTask;
        }

        public Task<TrafficLightCommandResult> SendSignalAsync(TrafficLightSignalState state, CancellationToken cancellationToken = default)
        {
            SentSignals.Add(state);
            SetStatus(Status with
            {
                ConnectionState = TrafficLightConnectionState.Connected,
                ActiveSignal = state,
                LastCommandText = TrafficLightProtocol.ToSerialCommand(state),
                LastError = null
            });
            return Task.FromResult(new TrafficLightCommandResult(true, $"Sent \"{TrafficLightProtocol.ToSerialCommand(state)}\".", Status));
        }

        public Task SetAllRedAsync(CancellationToken cancellationToken = default) => SendSignalAsync(TrafficLightSignalState.AllRed, cancellationToken);
        public Task SetLeftGreenAsync(CancellationToken cancellationToken = default) => SendSignalAsync(TrafficLightSignalState.LeftGreen, cancellationToken);
        public Task SetRightGreenAsync(CancellationToken cancellationToken = default) => SendSignalAsync(TrafficLightSignalState.RightGreen, cancellationToken);

        public void SetStatus(TrafficLightStatus status)
        {
            Status = status;
            _statusChanged?.Invoke(this, status);
        }
    }

    private sealed class FakeTrafficLightSettingsStore : ITrafficLightSettingsStore
    {
        public TrafficLightSettings Stored { get; private set; } = TrafficLightSettings.Disabled;

        public Task<TrafficLightSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrafficLightSettingsLoadResult(Stored, null));

        public Task SaveAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default)
        {
            Stored = settings;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public Task SuperAdminTrafficLightSettings_LoadsSavesAndTestsSignals() => WpfTestHost.RunAsync(async () =>
    {
        var store = new FakeTrafficLightSettingsStore();
        var lightService = new FakeTrafficLightService();
        var configService = new TrafficLightConfigurationService(
            store,
            lightService,
            new FakeUserContext(),
            new FakeExceptionLogger());

        using var vm = new TrafficLightSettingsViewModel(configService, lightService, new FakeExceptionLogger());
        await vm.LoadAsync();

        vm.AvailablePorts.Should().Contain(new[] { "COM3", "COM4" });
        vm.IsEnabled = true;
        vm.PortName = "COM4";
        vm.BaudRate = 115200;

        await vm.SaveCommand.ExecuteAsync(null);

        store.Stored.IsEnabled.Should().BeTrue();
        store.Stored.PortName.Should().Be("COM4");
        vm.IsConnected.Should().BeTrue();
        vm.StatusText.Should().Be("Connected (COM4)");

        await vm.TestLeftCommand.ExecuteAsync(null);
        await vm.TestRightCommand.ExecuteAsync(null);
        await vm.TestAllRedCommand.ExecuteAsync(null);

        lightService.SentSignals.Should().Equal(
            TrafficLightSignalState.LeftGreen,
            TrafficLightSignalState.RightGreen,
            TrafficLightSignalState.AllRed);
    });

    [Fact]
    public Task OperationPageViewModel_ManualButtons_SendSignalsAndUpdateLampState() => WpfTestHost.RunAsync(async () =>
    {
        var lightService = new FakeTrafficLightService();
        using var vm = new OperationPageViewModel(
            (TransactionApplicationService)RuntimeHelpers.GetUninitializedObject(typeof(TransactionApplicationService)),
            (SystemSettingsManagementService)RuntimeHelpers.GetUninitializedObject(typeof(SystemSettingsManagementService)),
            new IndicatorStateStore(),
            new FakeExceptionLogger(),
            () => throw new InvalidOperationException("not needed"),
            () => throw new InvalidOperationException("not needed"),
            (ErpQueueAttentionMonitor)RuntimeHelpers.GetUninitializedObject(typeof(ErpQueueAttentionMonitor)),
            new FakeAnprCamera(),
            lightService);

        vm.IsTrafficLightEnabled.Should().BeFalse();
        vm.TrafficLightStatus.Should().Be("Disabled");
        vm.SetTrafficLightLeftCommand.CanExecute(null).Should().BeFalse();

        await lightService.ApplyConfigurationAsync(new TrafficLightSettings(true, "COM3", 115200));
        await WpfTestHost.DrainAsync();

        vm.IsTrafficLightEnabled.Should().BeTrue();
        vm.TrafficLightStatus.Should().Be("Connected (COM3)");
        vm.SetTrafficLightLeftCommand.CanExecute(null).Should().BeTrue();

        await vm.SetTrafficLightLeftCommand.ExecuteAsync(null);
        vm.IsTrafficLightLeftGreen.Should().BeTrue();
        vm.IsTrafficLightRightGreen.Should().BeFalse();
        vm.IsTrafficLightAllRed.Should().BeFalse();

        await vm.SetTrafficLightRightCommand.ExecuteAsync(null);
        vm.IsTrafficLightLeftGreen.Should().BeFalse();
        vm.IsTrafficLightRightGreen.Should().BeTrue();

        await vm.SetTrafficLightAllRedCommand.ExecuteAsync(null);
        vm.IsTrafficLightAllRed.Should().BeTrue();

        lightService.SentSignals.Should().Equal(
            TrafficLightSignalState.LeftGreen,
            TrafficLightSignalState.RightGreen,
            TrafficLightSignalState.AllRed);
    });
}
