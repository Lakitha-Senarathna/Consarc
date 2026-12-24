using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Features.Erp.GatePass;

namespace TruckMate.Infrastructure.Erp;

/// <summary>
/// HTTP transport for the ERP Weighbridge API. Sends the API key as a Bearer token, never logs it, never follows redirects
/// (a redirect would leak the key to another host) and never throws for transport problems: they come back as a response
/// without a status code so callers can classify them.
/// </summary>
public sealed class GatePassApiClient : IGatePassApiClient
{
    public const string HttpClientName = "TruckMate.GatePassErp";
    private const int BodyLimit = 256 * 1024;

    private readonly IHttpClientFactory _clientFactory;
    private readonly ILogger<GatePassApiClient> _logger;

    public GatePassApiClient(IHttpClientFactory clientFactory, ILogger<GatePassApiClient> logger)
    {
        _clientFactory = clientFactory;
        _logger = logger;
    }

    public async Task<GatePassHttpResponse> SendAsync(GatePassHttpRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var stopwatch = Stopwatch.StartNew();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 1, 300)));

        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Url);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (!string.IsNullOrWhiteSpace(request.ApiKey))
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey);
            // Correlation id only: the Weighbridge API guide does not document an Idempotency-Key header, so duplicate
            // protection never depends on it (see GatePassSyncProcessor.ReconcileAsync).
            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
                message.Headers.TryAddWithoutValidation("Idempotency-Key", request.IdempotencyKey);
            if (request.Body is not null)
                message.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");

            var client = _clientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseContentRead, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            stopwatch.Stop();

            // Method and status only: never the URL query, headers or body.
            _logger.LogInformation(
                "ERP Gate Pass call {Method} finished with HTTP {StatusCode} in {ElapsedMs} ms",
                request.Method, (int)response.StatusCode, stopwatch.ElapsedMilliseconds);

            return new GatePassHttpResponse
            {
                StatusCode = (int)response.StatusCode,
                Body = body.Length <= BodyLimit ? body : body[..BodyLimit],
                RetryAfter = ReadRetryAfter(response),
                Elapsed = stopwatch.Elapsed
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new GatePassHttpResponse
            {
                ErrorType = "Timeout",
                ErrorMessage = $"no answer within {request.TimeoutSeconds} seconds",
                Elapsed = stopwatch.Elapsed
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UriFormatException)
        {
            stopwatch.Stop();
            _logger.LogWarning("ERP Gate Pass call {Method} failed before a response: {ErrorType}", request.Method, ex.GetType().Name);
            return new GatePassHttpResponse
            {
                ErrorType = ex.GetType().Name,
                ErrorMessage = ex.InnerException?.Message ?? ex.Message,
                Elapsed = stopwatch.Elapsed
            };
        }
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is TimeSpan delta)
            return delta;

        if (header?.Date is DateTimeOffset date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : null;
        }

        return null;
    }
}
