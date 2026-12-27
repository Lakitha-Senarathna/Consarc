using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Hardware;

namespace TruckMate.Infrastructure.Hardware.Lights;

/// <summary>
/// Starts the ESP32 traffic light service in the background when the host boots and disconnects cleanly on shutdown.
/// </summary>
public sealed class TrafficLightHostedService : IHostedService, IDisposable
{
    private readonly ITrafficLightService _service;
    private readonly ILogger<TrafficLightHostedService> _logger;
    private readonly CancellationTokenSource _stopping = new();
    private Task _startTask = Task.CompletedTask;

    public TrafficLightHostedService(
        ITrafficLightService service,
        ILogger<TrafficLightHostedService>? logger = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _logger = logger ?? NullLogger<TrafficLightHostedService>.Instance;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _startTask = Task.Run(async () =>
        {
            try
            {
                await _service.StartAsync(_stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Traffic light service could not be started.");
            }
        }, CancellationToken.None);

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping.Cancel();

        try
        {
            await _startTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        try
        {
            await _service.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Traffic light service did not stop cleanly.");
        }
    }

    public void Dispose() => _stopping.Dispose();
}
