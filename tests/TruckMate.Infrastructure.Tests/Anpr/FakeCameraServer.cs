using System.IO;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>
/// A tiny raw-socket HTTP server that behaves like a Hikvision camera's alertStream endpoint: Digest or Basic
/// authentication, a never-ending multipart response, and full control over what is written, how it is fragmented, and
/// when connections are dropped. Raw sockets (not HttpListener) so tests can split bytes and cut connections exactly.
/// </summary>
internal sealed class FakeCameraServer : IAsyncDisposable
{
    public enum AuthKind { None, Digest, Basic }

    private const string Realm = "FakeCamera";

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<int, ServerStream> _streams = new();
    private readonly ConcurrentBag<Task> _connectionTasks = new();
    private readonly Task _acceptLoop;
    private int _streamIds;

    private FakeCameraServer(int port)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public static FakeCameraServer Start(int port = 0) => new(port);

    public int Port { get; }
    public string Path { get; set; } = "/ISAPI/Event/notification/alertStream";
    public Uri Url => new($"http://127.0.0.1:{Port}{Path}");

    public AuthKind Auth { get; set; } = AuthKind.None;
    public string User { get; set; } = "admin";
    public string Password { get; set; } = "secret";

    /// <summary>When set, authenticated requests get this status line and an empty body instead of the stream.</summary>
    public int? FixedStatus { get; set; }

    /// <summary>Accept the TCP connection and the request, but never answer (simulates a hung camera).</summary>
    public bool BlackHole { get; set; }

    public string StreamContentType { get; set; } = "multipart/mixed; boundary=boundary";

    /// <summary>Scheme (Basic, Digest) of every Authorization header the server ever received.</summary>
    public ConcurrentQueue<string> AuthorizationSchemes { get; } = new();

    public long TotalConnections => Interlocked.Read(ref _totalConnections);
    public long UnauthorizedResponses => Interlocked.Read(ref _unauthorized);
    public long AuthenticatedRequests => Interlocked.Read(ref _authenticated);
    public long StreamsOpened => Interlocked.Read(ref _streamsOpened);
    public int ActiveStreams => _streams.Values.Count(s => !s.IsClosed);

    private long _totalConnections;
    private long _unauthorized;
    private long _authenticated;
    private long _streamsOpened;

    // ---- control -----------------------------------------------------------------------------------------------

    public async Task BroadcastAsync(byte[] data)
    {
        foreach (var stream in _streams.Values.Where(s => !s.IsClosed).ToArray())
            await stream.WriteAsync(data, 0, 0);
    }

    /// <summary>Writes the bytes in small pieces with a pause between them (fragmented network reads).</summary>
    public async Task BroadcastFragmentedAsync(byte[] data, int chunkSize, int delayMs = 1)
    {
        foreach (var stream in _streams.Values.Where(s => !s.IsClosed).ToArray())
            await stream.WriteAsync(data, chunkSize, delayMs);
    }

    /// <summary>Abruptly closes every open stream (camera reboot / cable pulled).</summary>
    public void DropAllStreams()
    {
        foreach (var stream in _streams.Values)
            stream.Abort();
    }

    public async Task<bool> WaitForActiveStreamsAsync(int count, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (ActiveStreams == count)
                return true;

            await Task.Delay(10);
        }

        return ActiveStreams == count;
    }

    // ---- server ------------------------------------------------------------------------------------------------

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_stopping.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stopping.Token);
                Interlocked.Increment(ref _totalConnections);
                _connectionTasks.Add(Task.Run(() => HandleConnectionAsync(client)));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (SocketException)
        {
        }
    }

    private async Task HandleConnectionAsync(TcpClient client)
    {
        using (client)
        {
            client.NoDelay = true;
            var network = client.GetStream();

            try
            {
                while (!_stopping.IsCancellationRequested)
                {
                    var request = await ReadRequestAsync(network);
                    if (request is null)
                        return;

                    if (request.Headers.TryGetValue("authorization", out var authorization))
                        AuthorizationSchemes.Enqueue(authorization.Split(' ')[0]);

                    if (BlackHole)
                    {
                        await Task.Delay(Timeout.Infinite, _stopping.Token);
                        return;
                    }

                    if (request.Path != Path)
                    {
                        await WriteStatusAsync(network, 404, "Not Found");
                        continue;
                    }

                    if (!IsAuthorized(request))
                    {
                        Interlocked.Increment(ref _unauthorized);
                        await WriteChallengeAsync(network);
                        continue;
                    }

                    Interlocked.Increment(ref _authenticated);

                    if (FixedStatus is { } status)
                    {
                        await WriteStatusAsync(network, status, "Status");
                        continue;
                    }

                    await StreamAsync(client, network);
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
            }
        }
    }

    private async Task StreamAsync(TcpClient client, NetworkStream network)
    {
        var id = Interlocked.Increment(ref _streamIds);
        var stream = new ServerStream(client, network);
        _streams[id] = stream;
        Interlocked.Increment(ref _streamsOpened);

        var header = "HTTP/1.1 200 OK\r\n" +
                     $"Content-Type: {StreamContentType}\r\n" +
                     "Connection: close\r\n" +
                     "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), 0, 0);

        // Returns when the client closes the connection (or we abort it).
        await stream.WaitForClientCloseAsync(_stopping.Token);
        stream.MarkClosed();
    }

    private bool IsAuthorized(HttpRequest request)
    {
        switch (Auth)
        {
            case AuthKind.None:
                return true;

            case AuthKind.Basic:
            {
                var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{User}:{Password}"));
                return request.Headers.TryGetValue("authorization", out var value) && value == expected;
            }

            case AuthKind.Digest:
                return request.Headers.TryGetValue("authorization", out var header) && ValidateDigest(header, request);
        }

        return false;
    }

    private bool ValidateDigest(string header, HttpRequest request)
    {
        if (!header.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase))
            return false;

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in SplitDigestParameters(header["Digest ".Length..]))
        {
            var equals = part.IndexOf('=');
            if (equals > 0)
                parameters[part[..equals].Trim()] = part[(equals + 1)..].Trim().Trim('"');
        }

        if (!parameters.TryGetValue("username", out var username) || username != User)
            return false;

        parameters.TryGetValue("uri", out var uri);
        parameters.TryGetValue("nonce", out var nonce);
        parameters.TryGetValue("response", out var response);
        parameters.TryGetValue("qop", out var qop);
        parameters.TryGetValue("nc", out var nc);
        parameters.TryGetValue("cnonce", out var cnonce);

        var ha1 = Md5($"{User}:{Realm}:{Password}");
        var ha2 = Md5($"{request.Method}:{uri}");
        var expected = string.IsNullOrEmpty(qop)
            ? Md5($"{ha1}:{nonce}:{ha2}")
            : Md5($"{ha1}:{nonce}:{nc}:{cnonce}:{qop}:{ha2}");

        return string.Equals(expected, response, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> SplitDigestParameters(string text)
    {
        var current = new StringBuilder();
        var inQuotes = false;
        foreach (var ch in text)
        {
            if (ch == '"')
                inQuotes = !inQuotes;

            if (ch == ',' && !inQuotes)
            {
                yield return current.ToString().Trim();
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
            yield return current.ToString().Trim();
    }

    private static string Md5(string value) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private async Task WriteChallengeAsync(NetworkStream network)
    {
        var authenticate = Auth == AuthKind.Basic
            ? $"WWW-Authenticate: Basic realm=\"{Realm}\"\r\n"
            : $"WWW-Authenticate: Digest realm=\"{Realm}\", qop=\"auth\", nonce=\"{Guid.NewGuid():N}\", opaque=\"abc\", algorithm=MD5\r\n";

        var response = "HTTP/1.1 401 Unauthorized\r\n" + authenticate + "Content-Length: 0\r\n\r\n";
        await network.WriteAsync(Encoding.ASCII.GetBytes(response));
    }

    private static async Task WriteStatusAsync(NetworkStream network, int status, string reason)
    {
        var response = $"HTTP/1.1 {status} {reason}\r\nContent-Length: 0\r\n\r\n";
        await network.WriteAsync(Encoding.ASCII.GetBytes(response));
    }

    private static async Task<HttpRequest?> ReadRequestAsync(NetworkStream network)
    {
        var buffer = new List<byte>();
        var one = new byte[1];

        while (true)
        {
            var read = await network.ReadAsync(one);
            if (read == 0)
                return null;

            buffer.Add(one[0]);
            var count = buffer.Count;
            if (count >= 4 && buffer[count - 4] == '\r' && buffer[count - 3] == '\n' && buffer[count - 2] == '\r' && buffer[count - 1] == '\n')
                break;

            if (count > 16 * 1024)
                return null;
        }

        var lines = Encoding.ASCII.GetString(buffer.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var requestLine = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        var target = requestLine[1];
        var path = target.Contains('?') ? target[..target.IndexOf('?')] : target;
        return new HttpRequest(requestLine[0], path, headers);
    }

    private sealed record HttpRequest(string Method, string Path, Dictionary<string, string> Headers);

    private sealed class ServerStream
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _network;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _isClosed;

        public ServerStream(TcpClient client, NetworkStream network)
        {
            _client = client;
            _network = network;
        }

        public bool IsClosed => _isClosed;

        public async Task WriteAsync(byte[] data, int chunkSize, int delayMs)
        {
            await _writeLock.WaitAsync();
            try
            {
                if (_isClosed)
                    return;

                if (chunkSize <= 0)
                {
                    await _network.WriteAsync(data);
                    return;
                }

                for (var offset = 0; offset < data.Length; offset += chunkSize)
                {
                    var length = Math.Min(chunkSize, data.Length - offset);
                    await _network.WriteAsync(data.AsMemory(offset, length));
                    await _network.FlushAsync();
                    if (delayMs > 0)
                        await Task.Delay(delayMs);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                MarkClosed();
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public async Task WaitForClientCloseAsync(CancellationToken token)
        {
            var buffer = new byte[256];
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var read = await _network.ReadAsync(buffer, token);
                    if (read == 0)
                        return;
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
            }
        }

        public void MarkClosed()
        {
            _isClosed = true;
            _closed.TrySetResult();
        }

        public void Abort()
        {
            MarkClosed();
            try
            {
                // Linger 0 = RST, like a camera that lost power. (TcpClient.Client is null once it was closed.)
                var socket = _client.Client;
                if (socket is not null)
                    socket.LingerState = new LingerOption(true, 0);

                _client.Close();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException or IOException or NullReferenceException)
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stopping.Cancel();
        _listener.Stop();

        foreach (var stream in _streams.Values)
            stream.Abort();

        try
        {
            await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.WhenAll(_connectionTasks).WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
        }
    }
}
