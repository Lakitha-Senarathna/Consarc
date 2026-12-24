namespace TruckMate.Application.Abstractions.Hardware;

public interface IBarrierController
{
    Task OpenLeftAsync(CancellationToken cancellationToken = default);
    Task OpenRightAsync(CancellationToken cancellationToken = default);
    Task CloseLeftAsync(CancellationToken cancellationToken = default);
    Task CloseRightAsync(CancellationToken cancellationToken = default);
    Task SendHeartbeatAsync(CancellationToken cancellationToken = default);
}