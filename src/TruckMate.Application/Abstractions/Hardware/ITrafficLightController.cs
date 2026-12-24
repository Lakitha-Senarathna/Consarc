namespace TruckMate.Application.Abstractions.Hardware;

public interface ITrafficLightController
{
    Task SetAllRedAsync(CancellationToken cancellationToken = default);
    Task SetLeftGreenAsync(CancellationToken cancellationToken = default);
    Task SetRightGreenAsync(CancellationToken cancellationToken = default);
}