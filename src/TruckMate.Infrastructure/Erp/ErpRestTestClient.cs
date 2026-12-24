using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.DTOs.Erp;

namespace TruckMate.Infrastructure.Erp;

public sealed class ErpRestTestClient : IErpRestTestClient
{
    private const int ResponsePreviewLimit = 64 * 1024;

    private readonly HttpClient _httpClient;
    private readonly ILogger<ErpRestTestClient> _logger;

    public ErpRestTestClient(HttpClient httpClient, ILogger<ErpRestTestClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ErpHttpResultDto> SendAsync(
        ErpRestClientRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stopwatch = Stopwatch.StartNew();
        var safeRequestHeaders = BuildSafeRequestHeaders(request);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(request.Timeout);

        try
        {
            using var httpRequest = new HttpRequestMessage(new HttpMethod(request.Method), request.Url);
            ApplyHeaders(httpRequest, request);

            if (!string.IsNullOrWhiteSpace(request.BodyJson))
            {
                httpRequest.Content = new StringContent(request.BodyJson, Encoding.UTF8, request.ContentType);
            }

            using var response = await _httpClient.SendAsync(httpRequest, timeoutCts.Token);
            var responseBody = await response.Content.ReadAsStringAsync(timeoutCts.Token);

            stopwatch.Stop();
            _logger.LogInformation(
                "ERP REST test completed. Method={Method}; StatusCode={StatusCode}; ElapsedMs={ElapsedMs}",
                request.Method,
                (int)response.StatusCode,
                stopwatch.ElapsedMilliseconds);

            return new ErpHttpResultDto
            {
                IsSuccess = response.IsSuccessStatusCode,
                StatusCode = (int)response.StatusCode,
                Method = request.Method,
                Url = request.Url.ToString(),
                RequestHeaders = safeRequestHeaders,
                RequestBody = request.BodyJson,
                Elapsed = stopwatch.Elapsed,
                ResponseBodyPreview = Limit(responseBody)
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new ErpHttpResultDto
            {
                IsSuccess = false,
                Method = request.Method,
                Url = request.Url.ToString(),
                RequestHeaders = safeRequestHeaders,
                RequestBody = request.BodyJson,
                Elapsed = stopwatch.Elapsed,
                ErrorMessage = $"Request timed out after {request.Timeout.TotalSeconds:0} seconds."
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogWarning(
                ex,
                "ERP REST test failed before receiving a response. Method={Method}; ElapsedMs={ElapsedMs}",
                request.Method,
                stopwatch.ElapsedMilliseconds);

            return new ErpHttpResultDto
            {
                IsSuccess = false,
                Method = request.Method,
                Url = request.Url.ToString(),
                RequestHeaders = safeRequestHeaders,
                RequestBody = request.BodyJson,
                Elapsed = stopwatch.Elapsed,
                ErrorMessage = ex.Message
            };
        }
    }

    private static void ApplyHeaders(HttpRequestMessage httpRequest, ErpRestClientRequest request)
    {
        foreach (var (name, value) in request.Headers)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            httpRequest.Headers.TryAddWithoutValidation(name, value);
        }

        if (!string.IsNullOrWhiteSpace(request.ApiKeyHeaderName) &&
            !string.IsNullOrWhiteSpace(request.ApiKey) &&
            !httpRequest.Headers.Contains(request.ApiKeyHeaderName))
        {
            httpRequest.Headers.TryAddWithoutValidation(request.ApiKeyHeaderName, request.ApiKey);
        }

        httpRequest.Headers.Accept.Clear();
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private static string Limit(string value)
    {
        if (value.Length <= ResponsePreviewLimit)
            return value;

        return value[..ResponsePreviewLimit];
    }

    private static IReadOnlyDictionary<string, string> BuildSafeRequestHeaders(ErpRestClientRequest request)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in request.Headers)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            headers[name] = IsSensitiveHeader(name, request.ApiKeyHeaderName) ? "<redacted>" : value;
        }

        if (!string.IsNullOrWhiteSpace(request.ApiKeyHeaderName) &&
            !string.IsNullOrWhiteSpace(request.ApiKey))
        {
            headers[request.ApiKeyHeaderName] = "<redacted>";
        }

        headers["Accept"] = "application/json";
        headers["Content-Type"] = request.ContentType;
        return headers;
    }

    private static bool IsSensitiveHeader(string name, string? apiKeyHeaderName)
    {
        return string.Equals(name, apiKeyHeaderName, StringComparison.OrdinalIgnoreCase) ||
               name.Contains("authorization", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("api-key", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("apikey", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("cookie", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("token", StringComparison.OrdinalIgnoreCase);
    }
}
