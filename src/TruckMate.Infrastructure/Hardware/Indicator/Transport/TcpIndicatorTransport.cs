using System.Net.Sockets;
using System.IO;
using System.Text;
using TruckMate.Application.Abstractions.Hardware;

namespace TruckMate.Infrastructure.Hardware.Indicator.Transport;

public sealed class TcpIndicatorTransport : IIndicatorTransport
{
    /// <summary>
    /// Upper bound for a single TCP connect attempt. Without it an unreachable address waits for the
    /// operating-system connect timeout (tens of seconds), which stalls startup and reconnect.
    /// </summary>
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(5);

    private readonly string _ipAddress;
    private readonly int _port;
    private readonly int _readDelayMs;
    private readonly TimeSpan _connectTimeout;

    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;
    private Task? _readTask;
    private readonly object _sync = new();

    public event EventHandler<string>? DataReceived;
    public event EventHandler<string>? StatusChanged;

    public bool IsConnected => _client?.Connected == true && _stream is not null;

    public TcpIndicatorTransport(string ipAddress, int port, int readDelayMs = 10, TimeSpan? connectTimeout = null)
    {
        _ipAddress = ipAddress;
        _port = port;
        _readDelayMs = readDelayMs;
        _connectTimeout = connectTimeout is { } value && value > TimeSpan.Zero
            ? value
            : DefaultConnectTimeout;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (_cts is not null)
                return;
        }

        TcpClient? client = null;
        try
        {
            client = new TcpClient();

            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connectCts.CancelAfter(_connectTimeout);

                try
                {
                    await client.ConnectAsync(_ipAddress, _port, connectCts.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Only our own timeout fired (the caller did not cancel): report it as a connection
                    // failure so the agent's reconnect policy handles it like any unreachable endpoint.
                    throw new TimeoutException(
                        $"TCP connect to {_ipAddress}:{_port} timed out after {_connectTimeout.TotalSeconds:0.##}s.");
                }
            }

            var stream = client.GetStream();

            lock (_sync)
            {
                _client = client;
                _stream = stream;
                _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _readTask = Task.Run(() => ReadLoopAsync(_cts.Token), _cts.Token);
                client = null;
            }

            StatusChanged?.Invoke(this, $"TCP connected: {_ipAddress}:{_port}");
        }
        catch (Exception ex) when (IsRecoverableTransportException(ex) || ex is OperationCanceledException)
        {
            try { client?.Close(); } catch { }
            throw;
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

            try { _stream?.Dispose(); } catch { }
            try { _client?.Close(); } catch { }

            _stream = null;
            _client = null;
        }

        if (readTask is not null)
        {
            try { await readTask.WaitAsync(cancellationToken); } catch { }
        }

        StatusChanged?.Invoke(this, "TCP disconnected.");
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (_stream is null)
                    break;

                if (_stream.DataAvailable)
                {
                    int bytesRead = await _stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                    if (bytesRead == 0)
                    {
                        StatusChanged?.Invoke(this, "TCP disconnected.");
                        break;
                    }

                    if (bytesRead > 0)
                    {
                        string chunk = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                        DataReceived?.Invoke(this, chunk);
                    }
                }

                await Task.Delay(_readDelayMs, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (IsRecoverableTransportException(ex))
            {
                StatusChanged?.Invoke(this, $"TCP read error: {ex.Message}");
                break;
            }
        }

        lock (_sync)
        {
            try { _stream?.Dispose(); } catch { }
            try { _client?.Close(); } catch { }
            _stream = null;
            _client = null;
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
    }

    private static bool IsRecoverableTransportException(Exception exception)
    {
        return exception is SocketException
            or TimeoutException
            or IOException
            or InvalidOperationException
            or ObjectDisposedException;
    }
}
