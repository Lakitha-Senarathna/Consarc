using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Erp;

public sealed partial class OdooWebJsonRpcMasterDataTransport : IOdooWebJsonRpcMasterDataTransport
{
    public const string HttpClientName = "OdooWebJsonRpc";
    private const int MaxResponseBytes = 1024 * 1024;

    /// <summary>Number of Odoo records requested per search_read call.</summary>
    public const int DefaultPageSize = 500;

    /// <summary>
    /// Safety ceiling for the complete catalog fetched for one master-data type.
    /// Exceeding it fails the fetch; the result is never silently truncated.
    /// </summary>
    public const int DefaultMaxTotalRecords = 10_000;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretProtector _secretProtector;
    private readonly ILogger<OdooWebJsonRpcMasterDataTransport> _logger;
    private readonly int _pageSize;
    private readonly int _maxTotalRecords;

    public OdooWebJsonRpcMasterDataTransport(
        IHttpClientFactory httpClientFactory,
        ISecretProtector secretProtector,
        ILogger<OdooWebJsonRpcMasterDataTransport> logger)
        : this(httpClientFactory, secretProtector, logger, DefaultPageSize, DefaultMaxTotalRecords)
    {
    }

    /// <summary>Allows the page size and safety ceiling to be overridden (used by tests).</summary>
    public OdooWebJsonRpcMasterDataTransport(
        IHttpClientFactory httpClientFactory,
        ISecretProtector secretProtector,
        ILogger<OdooWebJsonRpcMasterDataTransport> logger,
        int pageSize,
        int maxTotalRecords)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTotalRecords);

        _httpClientFactory = httpClientFactory;
        _secretProtector = secretProtector;
        _logger = logger;
        _pageSize = pageSize;
        _maxTotalRecords = maxTotalRecords;
    }

    public ErpInboundProtocol Protocol => ErpInboundProtocol.OdooWebJsonRpc;

    public async Task<Result<OdooAuthenticationTestResultDto>> TestAuthenticationAsync(
        ErpIntegrationProfile profile,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var validation = ValidateConnection(profile);
        if (!validation.IsSuccess)
            return Result<OdooAuthenticationTestResultDto>.Failure(validation.Error!);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(profile.RequestTimeoutSeconds));

        try
        {
            using var client = _httpClientFactory.CreateClient(HttpClientName);
            var authentication = await AuthenticateAsync(client, profile, timeoutCts.Token);
            stopwatch.Stop();
            if (!authentication.IsSuccess || authentication.Value is null)
                return Result<OdooAuthenticationTestResultDto>.Failure(authentication.Error!);

            await AuditSafeLogAsync("Odoo authentication test succeeded.", profile.Id, stopwatch.ElapsedMilliseconds);
            return Result<OdooAuthenticationTestResultDto>.Success(new OdooAuthenticationTestResultDto
            {
                IsSuccess = true,
                Uid = authentication.Value.Uid,
                Elapsed = stopwatch.Elapsed,
                Message = "Authentication Successful"
            });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<OdooAuthenticationTestResultDto>.Failure($"Odoo authentication timed out after {profile.RequestTimeoutSeconds} seconds.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Odoo authentication connection failed. ProfileId={ProfileId}", profile.Id);
            return Result<OdooAuthenticationTestResultDto>.Failure("TruckMate could not connect to Odoo. Verify the URL and network connection.");
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Odoo authentication returned malformed JSON. ProfileId={ProfileId}", profile.Id);
            return Result<OdooAuthenticationTestResultDto>.Failure("Odoo returned an invalid authentication response.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("maximum", StringComparison.OrdinalIgnoreCase))
        {
            return Result<OdooAuthenticationTestResultDto>.Failure(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Odoo authentication test failed. ProfileId={ProfileId}", profile.Id);
            return Result<OdooAuthenticationTestResultDto>.Failure("Odoo authentication failed. Verify the configured database, username and credential.");
        }
    }

    public async Task<Result<ErpMasterDataFetchResult>> FetchAsync(
        ErpIntegrationProfile profile,
        ErpMasterDataType masterDataType,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateConfiguration(profile, masterDataType);
        if (!validation.IsSuccess)
            return Result<ErpMasterDataFetchResult>.Failure(validation.Error!);

        var stopwatch = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(profile.RequestTimeoutSeconds));

        try
        {
            using var client = _httpClientFactory.CreateClient(HttpClientName);
            var authentication = await AuthenticateAsync(client, profile, timeoutCts.Token);
            if (!authentication.IsSuccess || authentication.Value is null)
                return Result<ErpMasterDataFetchResult>.Failure(authentication.Error!);

            cancellationToken.ThrowIfCancellationRequested();
            // Each page applies its own request timeout, so a large catalog is not bounded by one overall timeout.
            var fetch = await SearchReadAsync(client, profile, masterDataType, authentication.Value, cancellationToken);
            stopwatch.Stop();
            if (!fetch.IsSuccess || fetch.Value is null)
                return Result<ErpMasterDataFetchResult>.Failure(fetch.Error!);

            var endpoint = BuildEndpoint(profile.OdooBaseUrl!, $"web/dataset/call_kw/{fetch.Value.Model}/search_read");
            var safePreview = JsonSerializer.Serialize(fetch.Value.Records.Take(100), JsonOptions);
            _logger.LogInformation(
                "Odoo search_read completed. ProfileId={ProfileId}; DataType={DataType}; RecordCount={RecordCount}; ElapsedMs={ElapsedMs}",
                profile.Id,
                masterDataType,
                fetch.Value.Records.Count,
                stopwatch.ElapsedMilliseconds);

            return Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult
            {
                ProfileId = profile.Id,
                EndpointUrl = endpoint.ToString(),
                ResponseMappingJson = "{}",
                RawJson = safePreview,
                SafeRawResponsePreview = ErpHttpContentReader.Limit(safePreview, 64 * 1024),
                StatusCode = 200,
                DurationMilliseconds = stopwatch.ElapsedMilliseconds,
                Protocol = Protocol,
                NormalizedRecords = fetch.Value.Records,
                AuthenticatedUid = authentication.Value.Uid
            });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<ErpMasterDataFetchResult>.Failure($"Odoo request timed out after {profile.RequestTimeoutSeconds} seconds.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Odoo master-data connection failed. ProfileId={ProfileId}; DataType={DataType}", profile.Id, masterDataType);
            return Result<ErpMasterDataFetchResult>.Failure("TruckMate could not connect to Odoo. Verify the URL and network connection.");
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Odoo master-data response was malformed. ProfileId={ProfileId}; DataType={DataType}", profile.Id, masterDataType);
            return Result<ErpMasterDataFetchResult>.Failure("Odoo returned an invalid JSON-RPC response.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("maximum", StringComparison.OrdinalIgnoreCase))
        {
            return Result<ErpMasterDataFetchResult>.Failure(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Odoo master-data request failed. ProfileId={ProfileId}; DataType={DataType}", profile.Id, masterDataType);
            return Result<ErpMasterDataFetchResult>.Failure("Odoo master-data request failed. The error was logged.");
        }
    }

    private async Task<Result<AuthenticatedSession>> AuthenticateAsync(
        HttpClient client,
        ErpIntegrationProfile profile,
        CancellationToken cancellationToken)
    {
        var credential = _secretProtector.Unprotect(profile.EncryptedOdooCredential!);
        var endpoint = BuildEndpoint(profile.OdooBaseUrl!, "web/session/authenticate");
        var body = new
        {
            jsonrpc = "2.0",
            method = "call",
            @params = new
            {
                db = profile.OdooDatabase,
                login = profile.OdooUsername,
                password = credential
            },
            id = 1
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var raw = await ErpHttpContentReader.ReadBoundedAsync(response.Content, MaxResponseBytes, cancellationToken);

        if (!response.IsSuccessStatusCode)
            return Result<AuthenticatedSession>.Failure($"Odoo authentication returned HTTP {(int)response.StatusCode}.");

        using var document = JsonDocument.Parse(raw, JsonDocumentOptions);
        if (TryGetJsonRpcError(document.RootElement, out var error))
        {
            _logger.LogWarning("Odoo authentication JSON-RPC error. ProfileId={ProfileId}; Code={Code}; Message={Message}", profile.Id, error.Code, error.Message);
            return Result<AuthenticatedSession>.Failure("Odoo authentication failed. Verify the configured database, username and credential.");
        }

        if (!document.RootElement.TryGetProperty("result", out var result) ||
            !result.TryGetProperty("uid", out var uidElement) ||
            uidElement.ValueKind != JsonValueKind.Number ||
            !uidElement.TryGetInt64(out var uid) ||
            uid <= 0)
        {
            return Result<AuthenticatedSession>.Failure("Odoo authentication failed. Verify the configured database, username and credential.");
        }

        var cookieContainer = new CookieContainer();
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookieHeaders))
        {
            foreach (var header in setCookieHeaders)
                cookieContainer.SetCookies(endpoint, header);
        }

        var cookieHeader = cookieContainer.GetCookieHeader(endpoint);
        if (string.IsNullOrWhiteSpace(cookieHeader))
            return Result<AuthenticatedSession>.Failure("Odoo authentication succeeded but did not establish a web session.");

        return Result<AuthenticatedSession>.Success(new AuthenticatedSession(uid, cookieHeader));
    }

    private async Task<Result<SearchReadResult>> SearchReadAsync(
        HttpClient client,
        ErpIntegrationProfile profile,
        ErpMasterDataType masterDataType,
        AuthenticatedSession session,
        CancellationToken cancellationToken)
    {
        var mapping = GetMapping(profile, masterDataType);
        using var domainDocument = JsonDocument.Parse(mapping.DomainJson, JsonDocumentOptions);
        ValidateDomainElement(domainDocument.RootElement);
        var fields = new[] { mapping.ExternalIdField, mapping.CodeField, mapping.NameField, mapping.ActiveField }
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var endpoint = BuildEndpoint(profile.OdooBaseUrl!, $"web/dataset/call_kw/{Uri.EscapeDataString(mapping.Model)}/search_read");
        var domain = domainDocument.RootElement.Clone();

        // One preview must contain the complete catalog, so every page is fetched and appended in order.
        var records = new List<ErpMasterDataRecordDto>();
        var offset = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var page = await ReadPageAsync(
                client,
                profile,
                masterDataType,
                session,
                mapping,
                endpoint,
                domain,
                fields,
                offset,
                records.Count,
                cancellationToken);
            if (!page.IsSuccess || page.Value is null)
                return Result<SearchReadResult>.Failure(page.Error!);

            records.AddRange(page.Value);
            if (records.Count > _maxTotalRecords)
            {
                _logger.LogWarning(
                    "Odoo search_read exceeded the safety ceiling. ProfileId={ProfileId}; DataType={DataType}; Ceiling={Ceiling}; RecordsSeen={RecordsSeen}",
                    profile.Id,
                    masterDataType,
                    _maxTotalRecords,
                    records.Count);
                return Result<SearchReadResult>.Failure(
                    $"Odoo returned more than the maximum allowed record count of {_maxTotalRecords} for {masterDataType} data " +
                    $"({records.Count} records received so far). Nothing was loaded. " +
                    "Narrow the configured Odoo domain filter for this data type and try again.");
            }

            if (page.Value.Count < _pageSize)
                break;

            offset += page.Value.Count;
        }

        return Result<SearchReadResult>.Success(new SearchReadResult(mapping.Model, records));
    }

    private async Task<Result<List<ErpMasterDataRecordDto>>> ReadPageAsync(
        HttpClient client,
        ErpIntegrationProfile profile,
        ErpMasterDataType masterDataType,
        AuthenticatedSession session,
        OdooMapping mapping,
        Uri endpoint,
        JsonElement domain,
        string[] fields,
        int offset,
        int sourceIndexOffset,
        CancellationToken cancellationToken)
    {
        var body = new
        {
            jsonrpc = "2.0",
            method = "call",
            @params = new
            {
                model = mapping.Model,
                method = "search_read",
                args = new object[] { domain },
                kwargs = new
                {
                    fields,
                    limit = _pageSize,
                    offset,
                    // A stable order is required so consecutive pages never overlap or skip rows.
                    order = "id asc",
                    context = new Dictionary<string, object>
                    {
                        ["active_test"] = !mapping.IncludeInactive
                    }
                }
            },
            id = 2
        };

        // The request timeout applies to each page; the caller's token still cancels the whole fetch.
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(profile.RequestTimeoutSeconds));

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        request.Headers.TryAddWithoutValidation("Cookie", session.CookieHeader);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
        var raw = await ErpHttpContentReader.ReadBoundedAsync(response.Content, MaxResponseBytes, timeoutCts.Token);

        if (!response.IsSuccessStatusCode)
        {
            if ((int)response.StatusCode is 401 or 403)
                return Result<List<ErpMasterDataRecordDto>>.Failure($"Odoo authentication succeeded, but this user does not have permission to read {masterDataType} data.");

            return Result<List<ErpMasterDataRecordDto>>.Failure($"Odoo search_read returned HTTP {(int)response.StatusCode}.");
        }

        using var document = JsonDocument.Parse(raw, JsonDocumentOptions);
        if (TryGetJsonRpcError(document.RootElement, out var error))
        {
            _logger.LogWarning(
                "Odoo search_read JSON-RPC error. ProfileId={ProfileId}; DataType={DataType}; Code={Code}; Message={Message}",
                profile.Id,
                masterDataType,
                error.Code,
                error.Message);
            return Result<List<ErpMasterDataRecordDto>>.Failure(ClassifySearchReadError(error.Message, masterDataType));
        }

        if (!document.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
            return Result<List<ErpMasterDataRecordDto>>.Failure("Odoo returned an invalid search_read response.");

        var records = new List<ErpMasterDataRecordDto>();
        var sourceIndex = sourceIndexOffset;
        foreach (var row in result.EnumerateArray())
        {
            sourceIndex++;
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty(mapping.ExternalIdField, out var externalId) ||
                !row.TryGetProperty(mapping.CodeField, out var code) ||
                !row.TryGetProperty(mapping.NameField, out var name) ||
                !row.TryGetProperty(mapping.ActiveField, out var active))
            {
                return Result<List<ErpMasterDataRecordDto>>.Failure($"Odoo returned data, but the configured {masterDataType} field mapping is invalid.");
            }

            var validationErrors = new List<string>();
            records.Add(new ErpMasterDataRecordDto
            {
                SourceIndex = sourceIndex,
                ExternalId = ReadMappedText(externalId, mapping.ExternalIdField, validationErrors),
                Code = ReadMappedText(code, mapping.CodeField, validationErrors) ?? string.Empty,
                Name = ReadMappedText(name, mapping.NameField, validationErrors) ?? string.Empty,
                IsActive = ReadBoolean(active, mapping.ActiveField, validationErrors, defaultValue: true),
                ValidationError = validationErrors.Count == 0
                    ? null
                    : string.Join(" ", validationErrors.Distinct(StringComparer.Ordinal))
            });
        }

        return Result<List<ErpMasterDataRecordDto>>.Success(records);
    }

    private static Result ValidateConnection(ErpIntegrationProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.OdooBaseUrl) ||
            !Uri.TryCreate(profile.OdooBaseUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            return Result.Failure("Odoo Base URL must be an absolute HTTP or HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(profile.OdooDatabase) || string.IsNullOrWhiteSpace(profile.OdooUsername))
            return Result.Failure("Odoo database and username are required.");

        if (string.IsNullOrWhiteSpace(profile.EncryptedOdooCredential))
            return Result.Failure("Odoo credential is not configured.");

        return Result.Success();
    }

    private static Result ValidateConfiguration(ErpIntegrationProfile profile, ErpMasterDataType type)
    {
        var connection = ValidateConnection(profile);
        if (!connection.IsSuccess)
            return connection;

        var mapping = GetMapping(profile, type);
        if (!IsOdooIdentifier(mapping.Model) ||
            !IsOdooIdentifier(mapping.ExternalIdField) ||
            !IsOdooIdentifier(mapping.CodeField) ||
            !IsOdooIdentifier(mapping.NameField) ||
            !IsOdooIdentifier(mapping.ActiveField))
        {
            return Result.Failure($"The configured Odoo {type} model or field name is invalid.");
        }

        try
        {
            using var document = JsonDocument.Parse(mapping.DomainJson, JsonDocumentOptions);
            ValidateDomainElement(document.RootElement);
        }
        catch (JsonException)
        {
            return Result.Failure($"The configured Odoo {type} domain is not valid JSON data.");
        }
        catch (ArgumentException ex)
        {
            return Result.Failure(ex.Message);
        }

        return Result.Success();
    }

    private static OdooMapping GetMapping(ErpIntegrationProfile profile, ErpMasterDataType type)
    {
        return type == ErpMasterDataType.Supplier
            ? new OdooMapping(profile.SupplierModel, profile.SupplierDomainJson, profile.SupplierExternalIdField, profile.SupplierCodeField, profile.SupplierNameField, profile.SupplierActiveField, profile.SupplierIncludeInactive)
            : new OdooMapping(profile.MaterialModel, profile.MaterialDomainJson, profile.MaterialExternalIdField, profile.MaterialCodeField, profile.MaterialNameField, profile.MaterialActiveField, profile.MaterialIncludeInactive);
    }

    private static void ValidateDomainElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("Odoo domain must be a JSON array.");

        ValidateDomainValue(element, depth: 0);
    }

    private static void ValidateDomainValue(JsonElement element, int depth)
    {
        if (depth > 16)
            throw new ArgumentException("Odoo domain exceeds the maximum nesting depth.");

        if (element.ValueKind == JsonValueKind.Object || element.ValueKind == JsonValueKind.Undefined)
            throw new ArgumentException("Odoo domain may contain only JSON arrays and scalar values.");

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
                ValidateDomainValue(child, depth + 1);
        }
    }

    private static string ClassifySearchReadError(string message, ErpMasterDataType type)
    {
        if (message.Contains("access", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("permission", StringComparison.OrdinalIgnoreCase))
        {
            return $"Odoo authentication succeeded, but this user does not have permission to read {type} data.";
        }

        if (message.Contains("field", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("model", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("domain", StringComparison.OrdinalIgnoreCase))
        {
            return $"Odoo rejected the configured {type} model, domain or field mapping.";
        }

        return $"Odoo could not read {type} data.";
    }

    private static bool TryGetJsonRpcError(JsonElement root, out JsonRpcError error)
    {
        error = new JsonRpcError(null, string.Empty);
        if (!root.TryGetProperty("error", out var errorElement) || errorElement.ValueKind != JsonValueKind.Object)
            return false;

        int? code = errorElement.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var value) ? value : null;
        var message = errorElement.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String
            ? messageElement.GetString() ?? "JSON-RPC error"
            : "JSON-RPC error";
        error = new JsonRpcError(code, message);
        return true;
    }

    private static string? ReadMappedText(JsonElement element, string fieldName, List<string> validationErrors)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.False or JsonValueKind.Null => null,
            _ => AddUnsupportedMappingError(fieldName, validationErrors)
        };
    }

    private static bool ReadBoolean(
        JsonElement element,
        string fieldName,
        List<string> validationErrors,
        bool defaultValue)
    {
        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when element.TryGetInt32(out var number) => number != 0,
            JsonValueKind.String when bool.TryParse(element.GetString(), out var parsed) => parsed,
            _ => AddUnsupportedBooleanMappingError(fieldName, validationErrors, defaultValue)
        };
    }

    private static string? AddUnsupportedMappingError(string fieldName, List<string> validationErrors)
    {
        validationErrors.Add($"Mapped field '{fieldName}' contains an unsupported JSON value type.");
        return null;
    }

    private static bool AddUnsupportedBooleanMappingError(
        string fieldName,
        List<string> validationErrors,
        bool defaultValue)
    {
        validationErrors.Add($"Mapped field '{fieldName}' does not contain a supported boolean value.");
        return defaultValue;
    }

    private static Uri BuildEndpoint(string baseUrl, string relativePath) =>
        new($"{baseUrl.TrimEnd('/')}/{relativePath.TrimStart('/')}", UriKind.Absolute);

    private Task AuditSafeLogAsync(string message, int profileId, long elapsedMilliseconds)
    {
        _logger.LogInformation("{Message} ProfileId={ProfileId}; ElapsedMs={ElapsedMs}", message, profileId, elapsedMilliseconds);
        return Task.CompletedTask;
    }

    private static bool IsOdooIdentifier(string value) =>
        !string.IsNullOrWhiteSpace(value) && OdooIdentifierRegex().IsMatch(value);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonDocumentOptions JsonDocumentOptions = new() { MaxDepth = 32 };

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.CultureInvariant)]
    private static partial Regex OdooIdentifierRegex();

    private sealed record AuthenticatedSession(long Uid, string CookieHeader);
    private sealed record SearchReadResult(string Model, IReadOnlyList<ErpMasterDataRecordDto> Records);
    private sealed record OdooMapping(string Model, string DomainJson, string ExternalIdField, string CodeField, string NameField, string ActiveField, bool IncludeInactive);
    private sealed record JsonRpcError(int? Code, string Message);
}
