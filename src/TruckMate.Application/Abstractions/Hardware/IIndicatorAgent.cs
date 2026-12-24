using TruckMate.Application.Hardware.Models;

namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorAgent
{
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task ReloadAsync(CancellationToken cancellationToken = default);

    IndicatorConnectionState CurrentState { get; }
    event EventHandler<IndicatorReading>? ReadingUpdated;
    event EventHandler<IndicatorConnectionState>? StateChanged;
}