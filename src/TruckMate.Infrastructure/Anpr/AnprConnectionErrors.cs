using System.Net.Sockets;
using System.Security.Authentication;
using TruckMate.Application.Anpr;

namespace TruckMate.Infrastructure.Anpr;

public enum AnprFailureKind
{
    InvalidConfiguration = 0,
    Unreachable = 1,
    Timeout = 2,
    Authentication = 3,
    NotFound = 4,
    UnexpectedResponse = 5,
    Tls = 6,
    ServerError = 7,
    StreamInterrupted = 8,
    IdleTimeout = 9,
    Other = 10
}

/// <summary>
/// A connection or stream failure with a message that is already safe to show and log: it never contains the password,
/// URL credentials or query string.
/// </summary>
public sealed class AnprConnectException : Exception
{
    public AnprConnectException(AnprFailureKind kind, string safeMessage, Exception? inner = null)
        : base(safeMessage, inner)
    {
        Kind = kind;
    }

    public AnprFailureKind Kind { get; }

    public AnprTestOutcome ToTestOutcome() => Kind switch
    {
        AnprFailureKind.InvalidConfiguration => AnprTestOutcome.InvalidConfiguration,
        AnprFailureKind.Unreachable => AnprTestOutcome.Unreachable,
        AnprFailureKind.Timeout or AnprFailureKind.IdleTimeout => AnprTestOutcome.Timeout,
        AnprFailureKind.Authentication => AnprTestOutcome.AuthenticationFailed,
        AnprFailureKind.NotFound => AnprTestOutcome.EndpointNotFound,
        AnprFailureKind.UnexpectedResponse => AnprTestOutcome.UnexpectedResponse,
        AnprFailureKind.Tls => AnprTestOutcome.TlsError,
        _ => AnprTestOutcome.Error
    };
}

/// <summary>Maps low-level exceptions to short, secret-free, operator-readable messages.</summary>
public static class AnprErrorSanitizer
{
    /// <summary>host:port only: no credentials, path or query, so it can be shown and logged freely.</summary>
    public static string DescribeEndpoint(Uri uri) => $"{uri.Host}:{uri.Port}";

    public static AnprConnectException FromException(Exception exception, Uri endpoint)
    {
        var target = DescribeEndpoint(endpoint);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case AnprConnectException known:
                    return known;

                case AuthenticationException:
                    return new AnprConnectException(
                        AnprFailureKind.Tls,
                        "The secure (HTTPS) connection failed: the camera certificate is not trusted or does not match its address.",
                        exception);

                case SocketException socket:
                    return FromSocket(socket, target, exception);

                case TimeoutException:
                    return new AnprConnectException(
                        AnprFailureKind.Timeout,
                        $"The camera at {target} did not respond in time.",
                        exception);
            }
        }

        return exception switch
        {
            AnprStreamFramingException => new AnprConnectException(
                AnprFailureKind.StreamInterrupted,
                "The camera sent data in an unexpected format. Reconnecting.",
                exception),
            IOException => new AnprConnectException(
                AnprFailureKind.StreamInterrupted,
                "The connection to the camera was interrupted.",
                exception),
            HttpRequestException => new AnprConnectException(
                AnprFailureKind.Unreachable,
                $"The camera at {target} could not be reached.",
                exception),
            _ => new AnprConnectException(
                AnprFailureKind.Other,
                $"Unexpected ANPR communication error ({exception.GetType().Name}).",
                exception)
        };
    }

    private static AnprConnectException FromSocket(SocketException socket, string target, Exception original)
    {
        return socket.SocketErrorCode switch
        {
            SocketError.ConnectionRefused => new AnprConnectException(
                AnprFailureKind.Unreachable,
                $"The camera at {target} refused the connection.",
                original),
            SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => new AnprConnectException(
                AnprFailureKind.Unreachable,
                $"The camera address {target} could not be resolved.",
                original),
            SocketError.TimedOut => new AnprConnectException(
                AnprFailureKind.Timeout,
                $"The camera at {target} did not respond in time.",
                original),
            SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown => new AnprConnectException(
                AnprFailureKind.StreamInterrupted,
                "The connection to the camera was lost.",
                original),
            _ => new AnprConnectException(
                AnprFailureKind.Unreachable,
                $"The camera at {target} is not reachable (camera off, cable disconnected or wrong address).",
                original)
        };
    }
}
