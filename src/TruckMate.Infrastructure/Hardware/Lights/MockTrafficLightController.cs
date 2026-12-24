using TruckMate.Application.Abstractions.Hardware;

namespace TruckMate.Infrastructure.Hardware.Lights;

public sealed class MockTrafficLightController : ITrafficLightController
{
    public Task SetAllRedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SetLeftGreenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SetRightGreenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}