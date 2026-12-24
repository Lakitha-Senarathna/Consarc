using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;

namespace TruckMate.Infrastructure.Anpr;

/// <summary>
/// Ties the ANPR service to the application host: starts it after the host is up and stops it on shutdown.
/// <see cref="StartAsync"/> returns immediately, so a missing or slow camera can never delay application start-up; the
/// saved settings are loaded and applied on a background task. If ANPR is disabled (the default) no connection is made.
/// </summary>
public sealed class AnprHostedService : IHostedService, IDisposable
{
    private readonly IAnprCameraService _service;
    private readonly ILogger<AnprHostedService> _logger;
    private readonly CancellationTokenSource _stopping = new();
    private Task _startTask = Task.CompletedTask;

    public AnprHostedService(IAnprCameraService service, ILogger<AnprHostedService>? logger = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _logger = logger ?? NullLogger<AnprHostedService>.Instance;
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
                // Shutdown began while starting.
            }
            catch (Exception ex)
            {
                // ANPR is optional: a failure here must never affect the rest of the application.
                _logger.LogError(ex, "ANPR service could not be started.");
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
            _logger.LogError(ex, "ANPR service did not stop cleanly.");
        }
    }

    public void Dispose() => _stopping.Dispose();
}
