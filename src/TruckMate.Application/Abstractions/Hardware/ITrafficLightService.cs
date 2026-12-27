using TruckMate.Application.Hardware.Lights;

namespace TruckMate.Application.Abstractions.Hardware;

/// <summary>
/// Full lifecycle, port discovery, and signal-command contract for the ESP32 serial traffic light controller.
/// Extends <see cref="ITrafficLightController"/> so existing callers continue to work without changes.
/// </summary>
public interface ITrafficLightService : ITrafficLightController
{
    TrafficLightStatus Status { get; }

    event EventHandler<TrafficLightStatus>? StatusChanged;

    IReadOnlyList<string> GetAvailablePorts();

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    Task ApplyConfigurationAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default);

    Task<TrafficLightCommandResult> ConnectAsync(
        string portName,
        int baudRate = TrafficLightSettings.DefaultBaudRate,
        CancellationToken cancellationToken = default);

    Task DisconnectAsync(CancellationToken cancellationToken = default);

    Task<TrafficLightCommandResult> SendSignalAsync(
        TrafficLightSignalState state,
        CancellationToken cancellationToken = default);
}
