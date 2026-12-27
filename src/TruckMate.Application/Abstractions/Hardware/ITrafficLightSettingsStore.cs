using TruckMate.Application.Hardware.Lights;

namespace TruckMate.Application.Abstractions.Hardware;

public interface ITrafficLightSettingsStore
{
    Task<TrafficLightSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default);
}
