namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorTransport : IAsyncDisposable
{
    event EventHandler<string>? DataReceived;
    event EventHandler<string>? StatusChanged;

    Task ConnectAsync(CancellationToken cancellationToken);
    Task DisconnectAsync(CancellationToken cancellationToken);
    bool IsConnected { get; }
}