using System.Diagnostics;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Erp;

public sealed class RestErpMasterDataTransport : IErpMasterDataTransport
{
    private const int MaxResponseBytes = 1024 * 1024;
    private readonly HttpClient _httpClient;
    private readonly ISecretProtector _secretProtector;
    private readonly ILogger<RestErpMasterDataTransport> _logger;

    public RestErpMasterDataTransport(
        HttpClient httpClient,
        ISecretProtector secretProtector,
        ILogger<RestErpMasterDataTransport> logger)
    {
        _httpClient = httpClient;
        _secretProtector = secretProtector;
        _logger = logger;
    }

    public ErpInboundProtocol Protocol => ErpInboundProtocol.RestApi;

    public async Task<Result<ErpMasterDataFetchResult>> FetchAsync(
        ErpIntegrationProfile profile,
        ErpMasterDataType masterDataType,
        CancellationToken cancellationToken = default)
    {
        var isSupplier = masterDataType == ErpMasterDataType.Supplier;
        var enabled = isSupplier ? profile.SupplierGetEnabled : profile.MaterialGetEnabled;
        if (!enabled)
            return Result<ErpMasterDataFetchResult>.Failure(isSupplier ? "Supplier GET endpoint is disabled." : "Material GET endpoint is disabled.");

        var endpoint = isSupplier ? profile.SupplierGetEndpoint : profile.MaterialGetEndpoint;
        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            return Result<ErpMasterDataFetchResult>.Failure(isSupplier ? "Supplier GET endpoint is invalid." : "Material GET endpoint is invalid.");

        if (uri.Scheme is not ("http" or "https"))
            return Result<ErpMasterDataFetchResult>.Failure("ERP endpoint must use HTTP or HTTPS.");

        if (string.IsNullOrWhiteSpace(profile.EncryptedApiKey))
            return Result<ErpMasterDataFetchResult>.Failure("ERP API key is not configured.");

        var method = isSupplier ? profile.SupplierHttpMethod : profile.MaterialHttpMethod;
        if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            return Result<ErpMasterDataFetchResult>.Failure("ERP master-data synchronization supports GET endpoints only.");

        var headersJson = isSupplier ? profile.SupplierHeadersJson : profile.MaterialHeadersJson;
        var queryJson = isSupplier ? profile.SupplierQueryParametersJson : profile.MaterialQueryParametersJson;
        var mappingJson = isSupplier ? profile.SupplierResponseMappingJson : profile.MaterialResponseMappingJson;
        var url = AddQueryString(uri, queryJson);
        var apiKey = _secretProtector.Unprotect(profile.EncryptedApiKey);
        var stopwatch = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(profile.RequestTimeoutSeconds));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyHeaders(request, headersJson, profile.ApiKeyHeaderName, apiKey);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            var raw = await ErpHttpContentReader.ReadBoundedAsync(response.Content, MaxResponseBytes, timeoutCts.Token);
            stopwatch.Stop();

            _logger.LogInformation(
                "ERP REST master-data GET completed. DataType={DataType}; StatusCode={StatusCode}; ElapsedMs={ElapsedMs}",
                masterDataType,
                (int)response.StatusCode,
                stopwatch.ElapsedMilliseconds);

            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is 401 or 403)
                    return Result<ErpMasterDataFetchResult>.Failure("ERP authentication failed. Ask a Super Admin to verify the API key and endpoint permissions.");

                return Result<ErpMasterDataFetchResult>.Failure($"ERP returned HTTP {(int)response.StatusCode}.");
            }

            return Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult
            {
                ProfileId = profile.Id,
                EndpointUrl = url.ToString(),
                ResponseMappingJson = string.IsNullOrWhiteSpace(mappingJson) ? "{}" : mappingJson,
                RawJson = raw,
                SafeRawResponsePreview = ErpHttpContentReader.Limit(raw, 64 * 1024),
                StatusCode = (int)response.StatusCode,
                DurationMilliseconds = stopwatch.ElapsedMilliseconds,
                Protocol = Protocol
            });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<ErpMasterDataFetchResult>.Failure($"ERP request timed out after {profile.RequestTimeoutSeconds} seconds.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("maximum", StringComparison.OrdinalIgnoreCase))
        {
            return Result<ErpMasterDataFetchResult>.Failure(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ERP REST master-data GET failed. DataType={DataType}", masterDataType);
            return Result<ErpMasterDataFetchResult>.Failure("ERP connection failed.");
        }
    }

    private static void ApplyHeaders(HttpRequestMessage request, string? headersJson, string apiKeyHeaderName, string apiKey)
    {
        foreach (var (name, value) in ErpJsonHelper.ParseStringMap(headersJson))
        {
            if (!string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
                request.Headers.TryAddWithoutValidation(name, value);
        }

        if (!string.IsNullOrWhiteSpace(apiKeyHeaderName) && !request.Headers.Contains(apiKeyHeaderName))
            request.Headers.TryAddWithoutValidation(apiKeyHeaderName, apiKey);
    }

    private static Uri AddQueryString(Uri endpoint, string? queryJson)
    {
        var parameters = ErpJsonHelper.ParseStringMap(queryJson);
        if (parameters.Count == 0)
            return endpoint;

        var builder = new UriBuilder(endpoint);
        var existing = string.IsNullOrWhiteSpace(builder.Query) ? string.Empty : builder.Query.TrimStart('?') + "&";
        builder.Query = existing + string.Join("&", parameters.Select(x =>
            $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));
        return builder.Uri;
    }
}

internal static class ErpHttpContentReader
{
    public static async Task<string> ReadBoundedAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (memory.Length + read > maxBytes)
                throw new InvalidOperationException($"ERP response exceeded the maximum allowed size of {maxBytes / 1024} KB.");

            memory.Write(buffer, 0, read);
        }

        return global::System.Text.Encoding.UTF8.GetString(memory.ToArray());
    }

    public static string Limit(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
