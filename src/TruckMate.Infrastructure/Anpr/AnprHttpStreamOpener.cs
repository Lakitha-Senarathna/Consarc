using System.Net;
using System.Net.Http.Headers;
using TruckMate.Application.Anpr;

namespace TruckMate.Infrastructure.Anpr;

/// <summary>
/// An open camera event stream: the HTTP response headers have been received (status 200, acceptable content type) and the
/// body is available as a stream. Disposing it closes the HTTP connection and releases the handler.
/// </summary>
public sealed class AnprStreamConnection : IDisposable
{
    private readonly HttpClient _client;
    private readonly HttpResponseMessage _response;
    private bool _disposed;

    internal AnprStreamConnection(
        HttpClient client,
        HttpResponseMessage response,
        Stream stream,
        string? contentType,
        string? boundary)
    {
        _client = client;
        _response = response;
        Stream = stream;
        ContentType = contentType;
        Boundary = boundary;
    }

    public Stream Stream { get; }
    public string? ContentType { get; }
    public string? Boundary { get; }

    public IAnprStreamFramer CreateFramer(AnprServiceOptions options, bool captureImages = false) =>
        Boundary is not null
            ? new MultipartAnprFramer(
                Stream,
                Boundary,
                options.MaxEventBytes,
                options.MaxPartBytes,
                captureImages ? options.MaxSnapshotBytes : 0)
            : new PlainAnprFramer(Stream, ContentType, options.MaxEventBytes);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Stream.Dispose();
        _response.Dispose();
        _client.Dispose();
    }
}

/// <summary>
/// Opens the continuous HTTP event stream (<c>GET .../alertStream</c>). One short-lived <see cref="HttpClient"/> per
/// connection: no connection pooling, no cookies, no redirects and no proxy, so credentials can only ever be sent to the
/// configured camera. TLS validation is the platform default and is never relaxed.
/// </summary>
public static class AnprHttpStreamOpener
{
    public static Task<AnprStreamConnection> OpenAsync(
        AnprCameraSettings settings,
        AnprServiceOptions options,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return OpenAsync(settings.FrontEndpoint, options, timeout, cancellationToken);
    }

    public static async Task<AnprStreamConnection> OpenAsync(
        AnprCameraEndpointSettings settings,
        AnprServiceOptions options,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var endpoint = AnprSettingsValidator.TryParseEndpoint(settings.CameraApiUrl)
            ?? throw new AnprConnectException(
                AnprFailureKind.InvalidConfiguration,
                "The Camera API URL is not a valid http:// or https:// address.");

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            PreAuthenticate = false,
            ConnectTimeout = timeout,
            Credentials = BuildCredentials(settings, endpoint)
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            // The event stream never completes; only connect/headers and idle time are bounded (by our own tokens).
            Timeout = Timeout.InfiniteTimeSpan
        };

        HttpResponseMessage? response = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
            };
            request.Headers.Accept.ParseAdd("multipart/mixed, application/xml, application/json, */*");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            try
            {
                response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new AnprConnectException(
                    AnprFailureKind.Timeout,
                    $"The camera at {AnprErrorSanitizer.DescribeEndpoint(endpoint)} did not respond in time.");
            }

            ThrowForStatus(response, endpoint);

            var (mediaType, boundary) = ParseContentType(GetRawContentType(response));
            ValidateContentType(mediaType, boundary);

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new AnprStreamConnection(client, response, stream, mediaType, boundary);
        }
        catch (OperationCanceledException)
        {
            response?.Dispose();
            client.Dispose();
            throw;
        }
        catch (AnprConnectException)
        {
            response?.Dispose();
            client.Dispose();
            throw;
        }
        catch (Exception ex)
        {
            response?.Dispose();
            client.Dispose();
            throw AnprErrorSanitizer.FromException(ex, endpoint);
        }
    }

    private static CredentialCache BuildCredentials(AnprCameraEndpointSettings settings, Uri endpoint)
    {
        // Only the exact scheme the operator selected is offered. A camera that only offers a weaker scheme gets a 401
        // instead of a silent downgrade that would put the password on the wire in clear text.
        var scheme = settings.AuthenticationMode == AnprAuthenticationMode.Basic ? "Basic" : "Digest";
        var authority = new Uri(endpoint.GetLeftPart(UriPartial.Authority));

        var cache = new CredentialCache();
        cache.Add(authority, scheme, new NetworkCredential(settings.Username, settings.Password ?? string.Empty));
        return cache;
    }

    private static void ThrowForStatus(HttpResponseMessage response, Uri endpoint)
    {
        var status = (int)response.StatusCode;
        if (status == 200)
            return;

        var target = AnprErrorSanitizer.DescribeEndpoint(endpoint);
        throw status switch
        {
            401 or 403 => new AnprConnectException(
                AnprFailureKind.Authentication,
                "The camera rejected the user name or password (HTTP " + status + "). Check the credentials and the authentication mode."),
            404 or 405 => new AnprConnectException(
                AnprFailureKind.NotFound,
                $"The camera at {target} does not provide this event stream (HTTP {status}). Check the Camera API URL."),
            >= 300 and < 400 => new AnprConnectException(
                AnprFailureKind.UnexpectedResponse,
                $"The camera at {target} redirected the request (HTTP {status}); redirects are not followed. Use the final address."),
            >= 500 => new AnprConnectException(
                AnprFailureKind.ServerError,
                $"The camera at {target} reported an internal error (HTTP {status})."),
            _ => new AnprConnectException(
                AnprFailureKind.UnexpectedResponse,
                $"The camera at {target} answered with an unexpected status (HTTP {status}).")
        };
    }

    /// <summary>
    /// Resolves the HTTP snapshot endpoint: uses <see cref="AnprCameraSettings.SnapshotUrl"/> when configured, or falls
    /// back to the standard Hikvision ISAPI picture URL on the camera's host.
    /// </summary>
    public static Uri? ResolveSnapshotUri(AnprCameraSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ResolveSnapshotUri(settings.FrontEndpoint);
    }

    public static Uri? ResolveSnapshotUri(AnprCameraEndpointSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var explicitUri = AnprSettingsValidator.TryParseEndpoint(settings.SnapshotUrl);
        if (explicitUri is not null)
            return explicitUri;

        var streamUri = AnprSettingsValidator.TryParseEndpoint(settings.CameraApiUrl);
        if (streamUri is null)
            return null;

        var authority = new Uri(streamUri.GetLeftPart(UriPartial.Authority));
        return new Uri(authority, "/ISAPI/Streaming/channels/101/picture");
    }

    /// <summary>
    /// Performs a single bounded HTTP GET to fetch a camera snapshot JPEG/PNG. Returns null on any HTTP, network, or
    /// size failure so weighing save is never interrupted.
    /// </summary>
    public static Task<byte[]?> TryFetchSnapshotAsync(
        AnprCameraSettings settings,
        Uri snapshotUri,
        int maxSnapshotBytes,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return TryFetchSnapshotAsync(settings.FrontEndpoint, snapshotUri, maxSnapshotBytes, timeout, cancellationToken);
    }

    public static async Task<byte[]?> TryFetchSnapshotAsync(
        AnprCameraEndpointSettings settings,
        Uri snapshotUri,
        int maxSnapshotBytes,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(snapshotUri);

        if (maxSnapshotBytes <= 0)
            return null;

        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            PreAuthenticate = false,
            ConnectTimeout = timeout,
            Credentials = BuildCredentials(settings, snapshotUri)
        };

        using var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout
        };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, snapshotUri)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
            };
            request.Headers.Accept.ParseAdd("image/jpeg, image/png, image/*");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return null;

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!string.IsNullOrWhiteSpace(mediaType) && !MultipartAnprFramer.IsImage(mediaType))
                return null;

            if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maxSnapshotBytes)
                return null;

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, timeoutCts.Token).ConfigureAwait(false)) > 0)
            {
                if (memory.Length + read > maxSnapshotBytes)
                    return null;

                memory.Write(buffer, 0, read);
            }

            return memory.Length > 0 ? memory.ToArray() : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static string? GetRawContentType(HttpResponseMessage response)
    {
        // Some firmware sends a Content-Type HttpClient cannot parse; read the raw header so the boundary survives.
        if (response.Content.Headers.NonValidated.TryGetValues("Content-Type", out var values))
        {
            foreach (var value in values)
                return value;
        }

        return null;
    }

    internal static (string? MediaType, string? Boundary) ParseContentType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return (null, null);

        if (MediaTypeHeaderValue.TryParse(raw, out var parsed))
        {
            var boundary = parsed.Parameters
                .FirstOrDefault(p => string.Equals(p.Name, "boundary", StringComparison.OrdinalIgnoreCase))?.Value;
            return (parsed.MediaType, boundary?.Trim().Trim('"'));
        }

        // Fallback: manual split on ';'.
        var parts = raw.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string? manualBoundary = null;
        foreach (var part in parts.Skip(1))
        {
            var equals = part.IndexOf('=');
            if (equals > 0 && part[..equals].Trim().Equals("boundary", StringComparison.OrdinalIgnoreCase))
                manualBoundary = part[(equals + 1)..].Trim().Trim('"');
        }

        return (parts.FirstOrDefault(), manualBoundary);
    }

    private static void ValidateContentType(string? mediaType, string? boundary)
    {
        if (mediaType is null)
            return;

        if (mediaType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(boundary))
            {
                throw new AnprConnectException(
                    AnprFailureKind.UnexpectedResponse,
                    "The camera answered with a multipart stream without a boundary.");
            }

            return;
        }

        var acceptable = mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase)
            || mediaType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals("text/plain", StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase);

        if (!acceptable)
        {
            throw new AnprConnectException(
                AnprFailureKind.UnexpectedResponse,
                $"The address did not return a camera event stream (content type {mediaType}). Check the Camera API URL.");
        }
    }
}
