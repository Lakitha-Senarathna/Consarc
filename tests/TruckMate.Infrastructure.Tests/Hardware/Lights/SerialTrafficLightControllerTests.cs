using FluentAssertions;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Lights;
using TruckMate.Infrastructure.Hardware.Lights;

namespace TruckMate.Infrastructure.Tests.Hardware.Lights;

public sealed class SerialTrafficLightControllerTests
{
    private sealed class FakeSerialPortAdapter : ISerialPortAdapter
    {
        public FakeSerialPortAdapter(string portName, int baudRate)
        {
            PortName = portName;
            BaudRate = baudRate;
        }

        public string PortName { get; }
        public int BaudRate { get; }
        public bool IsOpen { get; private set; }
        public List<string> WrittenLines { get; } = new();
        public Exception? OpenException { get; set; }
        public Exception? WriteException { get; set; }

        public void Open()
        {
            if (OpenException is not null)
                throw OpenException;
            IsOpen = true;
        }

        public void Close() => IsOpen = false;
        public void DiscardInBuffer() { }
        public void DiscardOutBuffer() { }

        public void WriteLine(string text)
        {
            if (WriteException is not null)
                throw WriteException;
            WrittenLines.Add(text);
        }

        public void Dispose() => IsOpen = false;
    }

    private sealed class FakeEnumerator : ISerialPortEnumerator
    {
        private readonly IReadOnlyList<string> _ports;
        public FakeEnumerator(params string[] ports) => _ports = ports;
        public IReadOnlyList<string> GetPorts() => _ports;
    }

    private sealed class MemorySettingsStore : ITrafficLightSettingsStore
    {
        public TrafficLightSettings Settings { get; set; } = TrafficLightSettings.Disabled;

        public Task<TrafficLightSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrafficLightSettingsLoadResult(Settings, null));

        public Task SaveAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default)
        {
            Settings = settings;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task TrafficLightSettingsFileStore_RoundTrips_AndHandlesCorruptFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "TruckMateTrafficLightTests_" + Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(tempDir, "traffic-light.json");
        try
        {
            var store = new TrafficLightSettingsFileStore(filePath);

            var initial = await store.LoadAsync();
            initial.Settings.IsEnabled.Should().BeFalse();
            initial.Problem.Should().BeNull();

            await store.SaveAsync(new TrafficLightSettings(true, "COM7", 115200));

            var loaded = await store.LoadAsync();
            loaded.Problem.Should().BeNull();
            loaded.Settings.IsEnabled.Should().BeTrue();
            loaded.Settings.PortName.Should().Be("COM7");
            loaded.Settings.BaudRate.Should().Be(115200);

            await File.WriteAllTextAsync(filePath, "{ invalid json");
            var corrupt = await store.LoadAsync();
            corrupt.Settings.IsEnabled.Should().BeFalse();
            corrupt.Problem.Should().NotBeNullOrWhiteSpace();
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SendCommands_WriteExpectedProtocolLines_AndUpdateStatus()
    {
        var createdPorts = new List<FakeSerialPortAdapter>();
        var store = new MemorySettingsStore();
        using var sut = new SerialTrafficLightController(
            store,
            new FakeEnumerator("COM5"),
            (port, baud) =>
            {
                var adapter = new FakeSerialPortAdapter(port, baud);
                createdPorts.Add(adapter);
                return adapter;
            });

        await sut.ApplyConfigurationAsync(new TrafficLightSettings(true, "COM5", 115200));
        sut.Status.IsConnected.Should().BeTrue();
        sut.Status.PortName.Should().Be("COM5");

        await sut.SetLeftGreenAsync();
        sut.Status.ActiveSignal.Should().Be(TrafficLightSignalState.LeftGreen);

        await sut.SetRightGreenAsync();
        sut.Status.ActiveSignal.Should().Be(TrafficLightSignalState.RightGreen);

        await sut.SetAllRedAsync();
        sut.Status.ActiveSignal.Should().Be(TrafficLightSignalState.AllRed);

        createdPorts.Should().ContainSingle();
        createdPorts[0].WrittenLines.Should().Equal("LEFT", "RIGHT", "IDLE");
    }

    [Fact]
    public async Task SendSignalAsync_WhenDisabled_DoesNotOpenPortAndReturnsFailure()
    {
        var opened = false;
        using var sut = new SerialTrafficLightController(
            new MemorySettingsStore(),
            new FakeEnumerator("COM5"),
            (port, baud) =>
            {
                opened = true;
                return new FakeSerialPortAdapter(port, baud);
            });

        var result = await sut.SendSignalAsync(TrafficLightSignalState.LeftGreen);

        result.Success.Should().BeFalse();
        opened.Should().BeFalse();
        sut.Status.ConnectionState.Should().Be(TrafficLightConnectionState.Disabled);
    }

    [Fact]
    public async Task SendSignalAsync_WhenWriteFails_ClosesPortAndReportsConnectionError()
    {
        FakeSerialPortAdapter? portInstance = null;
        using var sut = new SerialTrafficLightController(
            new MemorySettingsStore(),
            new FakeEnumerator("COM5"),
            (port, baud) =>
            {
                portInstance = new FakeSerialPortAdapter(port, baud)
                {
                    WriteException = new IOException("USB disconnected")
                };
                return portInstance;
            });

        await sut.ApplyConfigurationAsync(new TrafficLightSettings(true, "COM5", 115200));
        var result = await sut.SendSignalAsync(TrafficLightSignalState.RightGreen);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("USB disconnected");
        sut.Status.ConnectionState.Should().Be(TrafficLightConnectionState.ConnectionError);
        portInstance!.IsOpen.Should().BeFalse();
    }
}
