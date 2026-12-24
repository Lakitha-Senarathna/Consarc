using TruckMate.Application.Abstractions.Hardware;

namespace TruckMate.Infrastructure.Hardware.Barrier;

public sealed class MockBarrierController : IBarrierController
{
    public Task OpenLeftAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task OpenRightAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task CloseLeftAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task CloseRightAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SendHeartbeatAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}