using System.IO.Ports;
using System.Text;
using TruckMate.Application.Abstractions.Hardware;

namespace TruckMate.Infrastructure.Hardware.Indicator.Transport;

public sealed class SerialIndicatorTransport : IIndicatorTransport
{
    /// <summary>
    /// Upper bound for a single SerialPort.Open() call so a stuck driver cannot freeze the caller.
    /// </summary>
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(5);

    private readonly SerialPort _serialPort;
    private readonly TimeSpan _connectTimeout;
    private CancellationTokenSource? _cts;
    private Task? _readTask;
    private readonly object _sync = new();

    public event EventHandler<string>? DataReceived;
    public event EventHandler<string>? StatusChanged;

    public bool IsConnected => _serialPort.IsOpen;

    public SerialIndicatorTransport(
        string portName,
        int baudRate,
        Parity parity,
        int dataBits,
        StopBits stopBits,
        int readTimeoutMs,
        TimeSpan? connectTimeout = null)
    {
        _connectTimeout = connectTimeout is { } value && value > TimeSpan.Zero
            ? value
            : DefaultConnectTimeout;

        _serialPort = new SerialPort(portName, baudRate, parity, dataBits, stopBits)
        {
            Encoding = Encoding.ASCII,
            Handshake = Handshake.None,
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = readTimeoutMs,
            WriteTimeout = readTimeoutMs
        };
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (_cts is not null)
                return;
        }

        Task? openTask = null;
        try
        {
            // SerialPort.Open() is synchronous and can block for a long time on a missing/hung driver.
            // Run it on a thread-pool thread (never on the caller/UI thread) and wait with a bound.
            // _sync is intentionally NOT held here so Disconnect/Dispose can never block behind a stuck open.
            openTask = Task.Run(() => _serialPort.Open());
            await openTask.WaitAsync(_connectTimeout, cancellationToken);

            lock (_sync)
            {
                if (_cts is not null)
                    return;

                _serialPort.DiscardInBuffer();
                _serialPort.DiscardOutBuffer();

                var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _cts = cts;
                _readTask = Task.Run(() => ReadLoopAsync(cts.Token), cts.Token);
            }

            StatusChanged?.Invoke(this, $"Serial connected: {_serialPort.PortName}");
        }
        catch (TimeoutException) when (openTask is { IsCompleted: false })
        {
            // The open did not finish in time. If it completes later, close the port again so a late
            // success cannot leave an orphaned open handle that blocks the next reconnect attempt.
            CloseWhenOpenEventuallyCompletes(openTask);

            var message =
                $"Serial open of {_serialPort.PortName} timed out after {_connectTimeout.TotalSeconds:0.##}s.";
            StatusChanged?.Invoke(this, $"Serial connect failed: {_serialPort.PortName} - timed out");
            throw new TimeoutException(message);
        }
        catch (OperationCanceledException) when (openTask is not null)
        {
            // Cancelled by the caller: make sure an open that finishes (now or later) is closed again.
            CloseWhenOpenEventuallyCompletes(openTask);
            throw;
        }
        catch (Exception ex) when (IsRecoverableTransportException(ex))
        {
            CloseQuietly();

            StatusChanged?.Invoke(this, $"Serial connect failed: {_serialPort.PortName} - {ex.Message}");
            throw;
        }
    }

    private void CloseWhenOpenEventuallyCompletes(Task openTask)
    {
        _ = openTask.ContinueWith(
            completed =>
            {
                // Observe any fault from the late open so it never becomes an unobserved task exception.
                _ = completed.Exception;
                CloseQuietly();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void CloseQuietly()
    {
        try
        {
            if (_serialPort.IsOpen)
                _serialPort.Close();
        }
        catch
        {
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        Task? readTask = null;

        lock (_sync)
        {
            _cts?.Cancel();
            readTask = _readTask;
            _readTask = null;
            _cts?.Dispose();
            _cts = null;

            if (_serialPort.IsOpen)
                _serialPort.Close();
        }

        if (readTask is not null)
        {
            try { await readTask.WaitAsync(cancellationToken); } catch { }
        }

        StatusChanged?.Invoke(this, "Serial disconnected.");
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                string chunk = _serialPort.ReadExisting();

                if (!string.IsNullOrEmpty(chunk))
                    DataReceived?.Invoke(this, chunk);

                await Task.Delay(10, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (IsRecoverableTransportException(ex))
            {
                StatusChanged?.Invoke(this, $"Serial read error: {ex.Message}");
                break;
            }
        }

        lock (_sync)
        {
            if (_serialPort.IsOpen)
            {
                try { _serialPort.Close(); } catch { }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await DisconnectAsync(CancellationToken.None);
        }
        catch
        {
        }

        _serialPort.Dispose();
    }

    private static bool IsRecoverableTransportException(Exception exception)
    {
        return exception is IOException
            or InvalidOperationException
            or UnauthorizedAccessException
            or TimeoutException
            or ObjectDisposedException;
    }
}
