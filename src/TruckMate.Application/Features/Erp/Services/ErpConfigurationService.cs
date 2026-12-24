using System.Text.Json;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.Services;

public sealed class ErpConfigurationService
{
    private readonly IErpIntegrationProfileRepository _profileRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;
    private readonly ISecretProtector _secretProtector;
    private readonly IErpRestTestClient _restClient;
    private readonly IErpMasterDataClient _masterDataClient;
    private readonly ErpInboundPreviewParser _inboundPreviewParser;
    private readonly ErpTransactionPayloadBuilder _payloadBuilder;
    private readonly ErpOutboundFieldCatalog _fieldCatalog;
    private readonly IDateTimeProvider _dateTimeProvider;

    public ErpConfigurationService(
        IErpIntegrationProfileRepository profileRepository,
        IAuditTrailRepository auditTrailRepository,
        IUnitOfWork unitOfWork,
        IUserContext userContext,
        ISecretProtector secretProtector,
        IErpRestTestClient restClient,
        IErpMasterDataClient masterDataClient,
        ErpInboundPreviewParser inboundPreviewParser,
        ErpTransactionPayloadBuilder payloadBuilder,
        ErpOutboundFieldCatalog fieldCatalog,
        IDateTimeProvider dateTimeProvider)
    {
        _profileRepository = profileRepository;
        _auditTrailRepository = auditTrailRepository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
        _secretProtector = secretProtector;
        _restClient = restClient;
        _masterDataClient = masterDataClient;
        _inboundPreviewParser = inboundPreviewParser;
        _payloadBuilder = payloadBuilder;
        _fieldCatalog = fieldCatalog;
        _dateTimeProvider = dateTimeProvider;
    }

    public IReadOnlyList<ErpOutboundFieldDefinitionDto> GetOutboundFields() => _fieldCatalog.GetFields();

    public async Task<Result<ErpProfileDto>> GetActiveProfileAsync(CancellationToken cancellationToken = default)
    {
        if (!EnsureSuperAdmin().IsSuccess)
            return Result<ErpProfileDto>.Failure("Only Super Admin can manage ERP integration settings.");

        var profile = await _profileRepository.GetActiveAsync(cancellationToken);
        return Result<ErpProfileDto>.Success(profile is null ? CreateDefaultDto() : Map(profile));
    }

    public async Task<Result<ErpProfileDto>> SaveAsync(
        SaveErpProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return Result<ErpProfileDto>.Failure(permission.Error!);

        var validation = Validate(request);
        if (validation.Count(x => x.Severity == ErpValidationSeverity.Error) > 0)
        {
            return Result<ErpProfileDto>.Failure(string.Join(
                Environment.NewLine,
                validation.Where(x => x.Severity == ErpValidationSeverity.Error).Select(x => x.Message)));
        }

        ErpIntegrationProfile? saved = null;
        await _unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            var profiles = await _profileRepository.GetAllAsync(token);
            foreach (var other in profiles.Where(x => !request.Id.HasValue || x.Id != request.Id.Value))
                other.Deactivate();

            var profile = request.Id.HasValue
                ? profiles.FirstOrDefault(x => x.Id == request.Id.Value)
                : null;

            if (profile is null)
            {
                profile = ErpIntegrationProfile.Create(request.Name, request.IsEnabled, request.IsActive, _dateTimeProvider.UtcNow);
                await _profileRepository.AddAsync(profile, token);
            }

            var previousSupplierProtocol = profile.SupplierInboundProtocol;
            var previousMaterialProtocol = profile.MaterialInboundProtocol;
            Apply(profile, request);
            saved = profile;

            await _auditTrailRepository.AddAsync(new AuditTrail(
                GetCurrentUserId(),
                "UpdateErpConfiguration",
                $"ERP integration profile '{profile.Name}' was saved.",
                null,
                BuildAuditSummary(profile)),
                token);

            if (previousSupplierProtocol != profile.SupplierInboundProtocol ||
                previousMaterialProtocol != profile.MaterialInboundProtocol)
            {
                await _auditTrailRepository.AddAsync(new AuditTrail(
                    GetCurrentUserId(),
                    "ChangeErpInboundProtocol",
                    "ERP inbound protocol selection was changed.",
                    $"Supplier={previousSupplierProtocol}; Material={previousMaterialProtocol}",
                    $"Supplier={profile.SupplierInboundProtocol}; Material={profile.MaterialInboundProtocol}"),
                    token);
            }

            if (!string.IsNullOrWhiteSpace(request.PlainOdooCredential))
            {
                await _auditTrailRepository.AddAsync(new AuditTrail(
                    GetCurrentUserId(),
                    "ReplaceOdooCredential",
                    "The Odoo inbound credential was replaced.",
                    null,
                    "Configured=True"),
                    token);
            }
        }, cancellationToken);

        return Result<ErpProfileDto>.Success(Map(saved!));
    }

    public async Task<Result<ErpHttpResultDto>> TestConnectionAsync(
        ErpConnectionTestRequest request,
        CancellationToken cancellationToken = default)
    {
        var profileResult = await GetRunnableProfileAsync(request.EndpointKind, cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
            return Result<ErpHttpResultDto>.Failure(profileResult.Error ?? "ERP profile is not configured.");

        if (request.EndpointKind == ErpEndpointKind.TransactionPost)
            return Result<ErpHttpResultDto>.Failure("Use Test POST for the outbound transaction endpoint.");

        var protocol = GetInboundProtocol(profileResult.Value, request.EndpointKind);
        if (protocol == ErpInboundProtocol.OdooWebJsonRpc)
        {
            var authentication = await _masterDataClient.TestOdooAuthenticationAsync(profileResult.Value.Id, cancellationToken);
            if (!authentication.IsSuccess || authentication.Value is null)
            {
                await AddAuditAsync(
                    "TestOdooAuthentication",
                    "Super Admin tested Odoo web authentication.",
                    $"ProfileId={profileResult.Value.Id}; Success=False",
                    cancellationToken);
                return Result<ErpHttpResultDto>.Failure(authentication.Error ?? "Odoo authentication failed.");
            }

            await AddAuditAsync(
                "TestOdooAuthentication",
                "Super Admin tested Odoo web authentication.",
                $"ProfileId={profileResult.Value.Id}; Success=True; DurationMs={authentication.Value.Elapsed.TotalMilliseconds:0}",
                cancellationToken);

            return Result<ErpHttpResultDto>.Success(new ErpHttpResultDto
            {
                IsSuccess = true,
                StatusCode = 200,
                Method = "POST",
                Url = $"{profileResult.Value.OdooBaseUrl?.TrimEnd('/') ?? string.Empty}/web/session/authenticate",
                Elapsed = authentication.Value.Elapsed,
                ResponseBodyPreview = $"Authentication Successful{Environment.NewLine}UID: {authentication.Value.Uid}"
            });
        }

        var clientRequest = BuildClientRequest(profileResult.Value, request.EndpointKind, null);
        var result = await _restClient.SendAsync(clientRequest, cancellationToken);
        return Result<ErpHttpResultDto>.Success(result);
    }

    public async Task<Result<ErpGetPreviewResultDto>> PreviewGetAsync(
        ErpGetPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var profileResult = await GetRunnableProfileAsync(request.EndpointKind, cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
            return Result<ErpGetPreviewResultDto>.Failure(profileResult.Error ?? "ERP profile is not configured.");

        var profile = profileResult.Value;
        if (request.EndpointKind == ErpEndpointKind.TransactionPost)
            return Result<ErpGetPreviewResultDto>.Failure("GET preview is available only for Supplier and Material endpoints.");

        var protocol = GetInboundProtocol(profile, request.EndpointKind);
        if (protocol == ErpInboundProtocol.OdooWebJsonRpc)
        {
            var fetch = request.EndpointKind == ErpEndpointKind.SupplierGet
                ? await _masterDataClient.FetchSuppliersAsync(profile.Id, cancellationToken)
                : await _masterDataClient.FetchMaterialsAsync(profile.Id, cancellationToken);
            if (!fetch.IsSuccess || fetch.Value is null)
            {
                var failedDataType = request.EndpointKind == ErpEndpointKind.SupplierGet ? "Supplier" : "Material";
                await AddAuditAsync(
                    $"PreviewOdoo{failedDataType}",
                    $"Super Admin previewed Odoo {failedDataType} data.",
                    $"ProfileId={profile.Id}; Protocol=OdooWebJsonRpc; Success=False",
                    cancellationToken);
                return Result<ErpGetPreviewResultDto>.Failure(fetch.Error ?? "Odoo preview failed.");
            }

            var rows = (fetch.Value.NormalizedRecords ?? Array.Empty<ErpMasterDataRecordDto>())
                .Take(request.MaxRows)
                .Select(ToPreviewRow)
                .ToList();
            var dataType = request.EndpointKind == ErpEndpointKind.SupplierGet ? "Supplier" : "Material";
            await AddAuditAsync(
                $"PreviewOdoo{dataType}",
                $"Super Admin previewed Odoo {dataType} data.",
                $"ProfileId={profile.Id}; Protocol=OdooWebJsonRpc; RecordCount={fetch.Value.NormalizedRecords?.Count ?? 0}; DurationMs={fetch.Value.DurationMilliseconds}",
                cancellationToken);

            return Result<ErpGetPreviewResultDto>.Success(new ErpGetPreviewResultDto
            {
                Http = new ErpHttpResultDto
                {
                    IsSuccess = true,
                    StatusCode = fetch.Value.StatusCode,
                    Method = "POST",
                    Url = fetch.Value.EndpointUrl,
                    Elapsed = TimeSpan.FromMilliseconds(fetch.Value.DurationMilliseconds),
                    ResponseBodyPreview = $"UID returned: {fetch.Value.AuthenticatedUid}{Environment.NewLine}Record Count: {fetch.Value.NormalizedRecords?.Count ?? 0}"
                },
                Rows = rows
            });
        }

        var clientRequest = BuildClientRequest(profile, request.EndpointKind, null);
        var http = await _restClient.SendAsync(clientRequest, cancellationToken);
        if (!http.IsSuccess)
        {
            return Result<ErpGetPreviewResultDto>.Success(new ErpGetPreviewResultDto
            {
                Http = http
            });
        }

        var mappingJson = request.EndpointKind == ErpEndpointKind.SupplierGet
            ? profile.SupplierResponseMappingJson
            : profile.MaterialResponseMappingJson;

        var parse = _inboundPreviewParser.ParseSampleRows(http.ResponseBodyPreview, mappingJson ?? "{}", request.MaxRows);
        if (!parse.IsSuccess || parse.Value is null)
            return Result<ErpGetPreviewResultDto>.Failure(parse.Error ?? "GET response could not be parsed.");

        return Result<ErpGetPreviewResultDto>.Success(new ErpGetPreviewResultDto
        {
            Http = http,
            Rows = parse.Value
        });
    }

    public async Task<Result<ErpPostPreviewResultDto>> PreviewPostPayloadAsync(
        ErpPostPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var profileResult = await GetActiveProfileEntityAsync(cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
            return Result<ErpPostPreviewResultDto>.Failure(profileResult.Error ?? "ERP profile is not configured.");

        return await _payloadBuilder.BuildAsync(profileResult.Value, request.WeighTransactionId, cancellationToken);
    }

    public async Task<Result<ErpHttpResultDto>> TestPostAsync(
        ErpTestPostRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.IsExplicitlyConfirmed)
            return Result<ErpHttpResultDto>.Failure("Explicit confirmation is required before sending a test POST.");

        if (string.IsNullOrWhiteSpace(request.PayloadJson))
            return Result<ErpHttpResultDto>.Failure("Test payload JSON is required.");

        try
        {
            using var document = JsonDocument.Parse(request.PayloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return Result<ErpHttpResultDto>.Failure("Test payload must be a JSON object.");
        }
        catch (JsonException)
        {
            return Result<ErpHttpResultDto>.Failure("Test payload is not valid JSON.");
        }

        var profileResult = await GetRunnableProfileAsync(ErpEndpointKind.TransactionPost, cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
            return Result<ErpHttpResultDto>.Failure(profileResult.Error ?? "ERP profile is not configured.");

        var clientRequest = BuildClientRequest(profileResult.Value, ErpEndpointKind.TransactionPost, request.PayloadJson);
        var result = await _restClient.SendAsync(clientRequest, cancellationToken);

        await _auditTrailRepository.AddAsync(new AuditTrail(
            GetCurrentUserId(),
            "TestErpPost",
            "Super Admin executed an explicitly confirmed ERP test POST.",
            null,
            $"StatusCode={result.StatusCode}; Success={result.IsSuccess}"),
            cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<ErpHttpResultDto>.Success(result);
    }

    public async Task<Result<string>> ExportActiveProfileAsync(CancellationToken cancellationToken = default)
    {
        var profileResult = await GetActiveProfileAsync(cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
            return Result<string>.Failure(profileResult.Error ?? "ERP profile is not configured.");

        var export = new ErpConfigurationExportDto
        {
            ExportedAtUtc = _dateTimeProvider.UtcNow,
            Profile = profileResult.Value.WithSecretRemoved()
        };

        return Result<string>.Success(JsonSerializer.Serialize(export, ErpJsonHelper.JsonOptions));
    }

    public Task<Result<ErpProfileDto>> ImportAsync(string json, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Task.FromResult(Result<ErpProfileDto>.Failure("Import JSON is required."));

        var export = JsonSerializer.Deserialize<ErpConfigurationExportDto>(json);
        if (export?.Profile is null)
            return Task.FromResult(Result<ErpProfileDto>.Failure("Import JSON does not contain an ERP profile."));

        var request = new SaveErpProfileRequest
        {
            Name = export.Profile.Name,
            IsEnabled = export.Profile.IsEnabled,
            IsActive = true,
            ApiKeyHeaderName = export.Profile.ApiKeyHeaderName,
            ContentType = export.Profile.ContentType,
            RequestTimeoutSeconds = export.Profile.RequestTimeoutSeconds,
            WorkerPollingSeconds = export.Profile.WorkerPollingSeconds,
            ProcessingRecoveryMinutes = export.Profile.ProcessingRecoveryMinutes,
            MaxRetryCount = export.Profile.MaxRetryCount,
            RetryDelay1Seconds = export.Profile.RetryDelay1Seconds,
            RetryDelay2Seconds = export.Profile.RetryDelay2Seconds,
            RetryDelay3Seconds = export.Profile.RetryDelay3Seconds,
            RetryDelay4Seconds = export.Profile.RetryDelay4Seconds,
            OptionalFieldBehavior = export.Profile.OptionalFieldBehavior,
            OutboundDateTimeFormat = export.Profile.OutboundDateTimeFormat,
            DefaultMaterialType = export.Profile.DefaultMaterialType,
            SupplierInboundProtocol = export.Profile.SupplierInboundProtocol,
            MaterialInboundProtocol = export.Profile.MaterialInboundProtocol,
            OdooBaseUrl = export.Profile.OdooBaseUrl,
            OdooDatabase = export.Profile.OdooDatabase,
            OdooUsername = export.Profile.OdooUsername,
            OdooSupplier = export.Profile.OdooSupplier,
            OdooMaterial = export.Profile.OdooMaterial,
            SupplierGet = export.Profile.SupplierGet,
            MaterialGet = export.Profile.MaterialGet,
            TransactionPost = export.Profile.TransactionPost
        };

        return SaveAsync(request, cancellationToken);
    }

    private async Task<Result<ErpIntegrationProfile>> GetRunnableProfileAsync(
        ErpEndpointKind endpointKind,
        CancellationToken cancellationToken)
    {
        var profileResult = await GetActiveProfileEntityAsync(cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
            return profileResult;

        var profile = profileResult.Value;
        if (!profile.IsEnabled)
            return Result<ErpIntegrationProfile>.Failure("ERP integration is disabled.");

        if (endpointKind == ErpEndpointKind.TransactionPost || GetInboundProtocol(profile, endpointKind) == ErpInboundProtocol.RestApi)
        {
            if (string.IsNullOrWhiteSpace(profile.EncryptedApiKey))
                return Result<ErpIntegrationProfile>.Failure("ERP API key is not configured.");
        }
        else if (string.IsNullOrWhiteSpace(profile.EncryptedOdooCredential))
        {
            return Result<ErpIntegrationProfile>.Failure("Odoo credential is not configured.");
        }

        return Result<ErpIntegrationProfile>.Success(profile);
    }

    private async Task<Result<ErpIntegrationProfile>> GetActiveProfileEntityAsync(CancellationToken cancellationToken)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return Result<ErpIntegrationProfile>.Failure(permission.Error!);

        var profile = await _profileRepository.GetActiveAsync(cancellationToken);
        return profile is null
            ? Result<ErpIntegrationProfile>.Failure("Active ERP profile was not found.")
            : Result<ErpIntegrationProfile>.Success(profile);
    }

    private void Apply(ErpIntegrationProfile profile, SaveErpProfileRequest request)
    {
        profile.UpdateCore(
            request.Name,
            request.IsEnabled,
            request.IsActive,
            request.ApiKeyHeaderName,
            request.ContentType,
            request.OptionalFieldBehavior,
            request.OutboundDateTimeFormat,
            request.DefaultMaterialType);

        profile.ConfigureTimeouts(
            request.RequestTimeoutSeconds,
            request.WorkerPollingSeconds,
            request.ProcessingRecoveryMinutes);

        profile.ConfigureRetryPolicy(
            request.MaxRetryCount,
            request.RetryDelay1Seconds,
            request.RetryDelay2Seconds,
            request.RetryDelay3Seconds,
            request.RetryDelay4Seconds);

        profile.ConfigureInboundProtocols(request.SupplierInboundProtocol, request.MaterialInboundProtocol);
        profile.ConfigureOdooConnection(request.OdooBaseUrl, request.OdooDatabase, request.OdooUsername);
        var supplierOdoo = WithOdooDefaults(request.OdooSupplier, isSupplier: true);
        var materialOdoo = WithOdooDefaults(request.OdooMaterial, isSupplier: false);
        profile.ConfigureOdooSupplier(
            supplierOdoo.Model,
            NormalizeDomainJson(supplierOdoo.DomainJson),
            supplierOdoo.ExternalIdField,
            supplierOdoo.CodeField,
            supplierOdoo.NameField,
            supplierOdoo.ActiveField,
            supplierOdoo.IncludeInactive);
        profile.ConfigureOdooMaterial(
            materialOdoo.Model,
            NormalizeDomainJson(materialOdoo.DomainJson),
            materialOdoo.ExternalIdField,
            materialOdoo.CodeField,
            materialOdoo.NameField,
            materialOdoo.ActiveField,
            materialOdoo.IncludeInactive);

        profile.ConfigureSupplierEndpoint(
            request.SupplierGet.IsEnabled,
            request.SupplierGet.EndpointUrl,
            request.SupplierGet.HttpMethod,
            ErpJsonHelper.NormalizeObjectJson(request.SupplierGet.HeadersJson),
            ErpJsonHelper.NormalizeObjectJson(request.SupplierGet.QueryParametersJson),
            ErpJsonHelper.NormalizeObjectJson(request.SupplierGet.MappingJson));

        profile.ConfigureMaterialEndpoint(
            request.MaterialGet.IsEnabled,
            request.MaterialGet.EndpointUrl,
            request.MaterialGet.HttpMethod,
            ErpJsonHelper.NormalizeObjectJson(request.MaterialGet.HeadersJson),
            ErpJsonHelper.NormalizeObjectJson(request.MaterialGet.QueryParametersJson),
            ErpJsonHelper.NormalizeObjectJson(request.MaterialGet.MappingJson));

        profile.ConfigureTransactionEndpoint(
            request.TransactionPost.IsEnabled,
            request.TransactionPost.EndpointUrl,
            request.TransactionPost.HttpMethod,
            ErpJsonHelper.NormalizeObjectJson(request.TransactionPost.HeadersJson),
            ErpJsonHelper.NormalizeObjectJson(request.TransactionPost.MappingJson));

        if (request.ClearApiKey)
            profile.StoreEncryptedApiKey(null);
        else if (!string.IsNullOrWhiteSpace(request.PlainApiKey))
            profile.StoreEncryptedApiKey(_secretProtector.Protect(request.PlainApiKey.Trim()));

        if (request.ClearOdooCredential)
            profile.StoreEncryptedOdooCredential(null);
        else if (!string.IsNullOrWhiteSpace(request.PlainOdooCredential))
            profile.StoreEncryptedOdooCredential(_secretProtector.Protect(request.PlainOdooCredential.Trim()));
    }

    private IReadOnlyList<ErpValidationIssueDto> Validate(SaveErpProfileRequest request)
    {
        var issues = new List<ErpValidationIssueDto>();
        AddRequired(issues, nameof(request.Name), request.Name, "Profile name is required.");
        AddRequired(issues, nameof(request.ApiKeyHeaderName), request.ApiKeyHeaderName, "API key header name is required.");
        AddRequired(issues, nameof(request.ContentType), request.ContentType, "Content type is required.");
        AddRequired(issues, nameof(request.OutboundDateTimeFormat), request.OutboundDateTimeFormat, "Outbound date/time format is required.");

        ValidateRange(issues, nameof(request.RequestTimeoutSeconds), request.RequestTimeoutSeconds, 5, 300, "Timeout must be between 5 and 300 seconds.");
        ValidateRange(issues, nameof(request.WorkerPollingSeconds), request.WorkerPollingSeconds, 1, 3600, "Worker polling must be between 1 and 3600 seconds.");
        ValidateRange(issues, nameof(request.ProcessingRecoveryMinutes), request.ProcessingRecoveryMinutes, 1, 1440, "Processing recovery must be between 1 and 1440 minutes.");
        ValidateRange(issues, nameof(request.MaxRetryCount), request.MaxRetryCount, 0, 4, "Max retry count must be between 0 and 4.");

        if (request.SupplierInboundProtocol == ErpInboundProtocol.RestApi)
            ValidateEndpoint(issues, "Supplier GET", request.SupplierGet, "GET");
        if (request.MaterialInboundProtocol == ErpInboundProtocol.RestApi)
            ValidateEndpoint(issues, "Material GET", request.MaterialGet, "GET");
        ValidateEndpoint(issues, "Transaction POST", request.TransactionPost, "POST");

        ValidateJson(issues, "Supplier headers JSON", request.SupplierGet.HeadersJson);
        ValidateJson(issues, "Supplier query parameters JSON", request.SupplierGet.QueryParametersJson);
        ValidateJson(issues, "Supplier response mapping JSON", request.SupplierGet.MappingJson);
        ValidateJson(issues, "Material headers JSON", request.MaterialGet.HeadersJson);
        ValidateJson(issues, "Material query parameters JSON", request.MaterialGet.QueryParametersJson);
        ValidateJson(issues, "Material response mapping JSON", request.MaterialGet.MappingJson);
        ValidateJson(issues, "Transaction headers JSON", request.TransactionPost.HeadersJson);
        ValidateJson(issues, "Transaction request mapping JSON", request.TransactionPost.MappingJson);
        ValidateTransactionMapping(issues, request.TransactionPost);

        if (request.SupplierInboundProtocol == ErpInboundProtocol.OdooWebJsonRpc ||
            request.MaterialInboundProtocol == ErpInboundProtocol.OdooWebJsonRpc)
        {
            ValidateOdooConnection(issues, request);
        }

        ValidateOdooMapping(issues, "Supplier", WithOdooDefaults(request.OdooSupplier, isSupplier: true));
        ValidateOdooMapping(issues, "Material", WithOdooDefaults(request.OdooMaterial, isSupplier: false));

        try
        {
            _ = _dateTimeProvider.UtcNow.ToString(request.OutboundDateTimeFormat);
        }
        catch (FormatException)
        {
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, nameof(request.OutboundDateTimeFormat), "Outbound date/time format is invalid."));
        }

        return issues;
    }

    private ErpRestClientRequest BuildClientRequest(
        ErpIntegrationProfile profile,
        ErpEndpointKind endpointKind,
        string? bodyJson)
    {
        var endpoint = GetEndpoint(profile, endpointKind);
        var url = AddQueryString(endpoint.Url, endpoint.QueryParametersJson);
        var apiKey = string.IsNullOrWhiteSpace(profile.EncryptedApiKey)
            ? null
            : _secretProtector.Unprotect(profile.EncryptedApiKey);

        return new ErpRestClientRequest
        {
            Url = url,
            Method = endpoint.HttpMethod,
            Headers = ErpJsonHelper.ParseStringMap(endpoint.HeadersJson),
            ApiKeyHeaderName = profile.ApiKeyHeaderName,
            ApiKey = apiKey,
            ContentType = profile.ContentType,
            BodyJson = bodyJson,
            Timeout = TimeSpan.FromSeconds(profile.RequestTimeoutSeconds)
        };
    }

    private static (string Url, string HttpMethod, string? HeadersJson, string? QueryParametersJson) GetEndpoint(
        ErpIntegrationProfile profile,
        ErpEndpointKind endpointKind)
    {
        return endpointKind switch
        {
            ErpEndpointKind.SupplierGet => (profile.SupplierGetEndpoint ?? string.Empty, profile.SupplierHttpMethod, profile.SupplierHeadersJson, profile.SupplierQueryParametersJson),
            ErpEndpointKind.MaterialGet => (profile.MaterialGetEndpoint ?? string.Empty, profile.MaterialHttpMethod, profile.MaterialHeadersJson, profile.MaterialQueryParametersJson),
            ErpEndpointKind.TransactionPost => (profile.TransactionPostEndpoint ?? string.Empty, profile.TransactionHttpMethod, profile.TransactionHeadersJson, null),
            _ => throw new ArgumentOutOfRangeException(nameof(endpointKind))
        };
    }

    private static Uri AddQueryString(string endpoint, string? queryParametersJson)
    {
        var builder = new UriBuilder(endpoint);
        var queryParameters = ErpJsonHelper.ParseStringMap(queryParametersJson);
        if (queryParameters.Count == 0)
            return builder.Uri;

        var existingQuery = string.IsNullOrWhiteSpace(builder.Query)
            ? string.Empty
            : builder.Query.TrimStart('?') + "&";

        builder.Query = existingQuery + string.Join("&", queryParameters.Select(x =>
            $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));

        return builder.Uri;
    }

    private ErpProfileDto Map(ErpIntegrationProfile profile)
    {
        return new ErpProfileDto
        {
            Id = profile.Id,
            Name = profile.Name,
            IsEnabled = profile.IsEnabled,
            IsActive = profile.IsActive,
            ApiKeyHeaderName = profile.ApiKeyHeaderName,
            HasApiKey = !string.IsNullOrWhiteSpace(profile.EncryptedApiKey),
            HasOdooCredential = !string.IsNullOrWhiteSpace(profile.EncryptedOdooCredential),
            OdooBaseUrl = profile.OdooBaseUrl ?? string.Empty,
            OdooDatabase = profile.OdooDatabase ?? string.Empty,
            OdooUsername = profile.OdooUsername ?? string.Empty,
            ContentType = profile.ContentType,
            RequestTimeoutSeconds = profile.RequestTimeoutSeconds,
            WorkerPollingSeconds = profile.WorkerPollingSeconds,
            ProcessingRecoveryMinutes = profile.ProcessingRecoveryMinutes,
            MaxRetryCount = profile.MaxRetryCount,
            RetryDelay1Seconds = profile.RetryDelay1Seconds,
            RetryDelay2Seconds = profile.RetryDelay2Seconds,
            RetryDelay3Seconds = profile.RetryDelay3Seconds,
            RetryDelay4Seconds = profile.RetryDelay4Seconds,
            OptionalFieldBehavior = profile.OptionalFieldBehavior,
            OutboundDateTimeFormat = profile.OutboundDateTimeFormat,
            DefaultMaterialType = profile.DefaultMaterialType,
            SupplierInboundProtocol = profile.SupplierInboundProtocol,
            MaterialInboundProtocol = profile.MaterialInboundProtocol,
            OdooSupplier = MapOdoo(
                profile.SupplierModel,
                profile.SupplierDomainJson,
                profile.SupplierExternalIdField,
                profile.SupplierCodeField,
                profile.SupplierNameField,
                profile.SupplierActiveField,
                profile.SupplierIncludeInactive),
            OdooMaterial = MapOdoo(
                profile.MaterialModel,
                profile.MaterialDomainJson,
                profile.MaterialExternalIdField,
                profile.MaterialCodeField,
                profile.MaterialNameField,
                profile.MaterialActiveField,
                profile.MaterialIncludeInactive),
            SupplierGet = MapEndpoint(profile.SupplierGetEnabled, profile.SupplierGetEndpoint, profile.SupplierHttpMethod, profile.SupplierHeadersJson, profile.SupplierQueryParametersJson, profile.SupplierResponseMappingJson),
            MaterialGet = MapEndpoint(profile.MaterialGetEnabled, profile.MaterialGetEndpoint, profile.MaterialHttpMethod, profile.MaterialHeadersJson, profile.MaterialQueryParametersJson, profile.MaterialResponseMappingJson),
            TransactionPost = MapEndpoint(profile.TransactionPostEnabled, profile.TransactionPostEndpoint, profile.TransactionHttpMethod, profile.TransactionHeadersJson, null, profile.TransactionRequestMappingJson)
        };
    }

    private static ErpEndpointConfigurationDto MapEndpoint(
        bool isEnabled,
        string? endpointUrl,
        string httpMethod,
        string? headersJson,
        string? queryParametersJson,
        string? mappingJson)
    {
        return new ErpEndpointConfigurationDto
        {
            IsEnabled = isEnabled,
            EndpointUrl = endpointUrl ?? string.Empty,
            HttpMethod = httpMethod,
            HeadersJson = string.IsNullOrWhiteSpace(headersJson) ? "{}" : headersJson,
            QueryParametersJson = string.IsNullOrWhiteSpace(queryParametersJson) ? "{}" : queryParametersJson,
            MappingJson = string.IsNullOrWhiteSpace(mappingJson) ? "{}" : mappingJson
        };
    }

    // A new installation starts with ERP synchronization switched off and no endpoint: nothing is posted anywhere until
    // a Super Admin configures this customer's own ERP details and enables it deliberately.
    private static ErpProfileDto CreateDefaultDto()
    {
        return new ErpProfileDto
        {
            Name = "Default ERP Profile",
            IsActive = true,
            DefaultMaterialType = null,
            SupplierInboundProtocol = ErpInboundProtocol.RestApi,
            MaterialInboundProtocol = ErpInboundProtocol.RestApi,
            OdooSupplier = WithOdooDefaults(new OdooInboundConfigurationDto(), isSupplier: true),
            OdooMaterial = WithOdooDefaults(new OdooInboundConfigurationDto(), isSupplier: false),
            SupplierGet = new ErpEndpointConfigurationDto
            {
                IsEnabled = false,
                HttpMethod = "GET",
                HeadersJson = "{}",
                QueryParametersJson = "{}",
                MappingJson = """
                              {
                                "code": "code",
                                "name": "name",
                                "external_id": "id",
                                "is_active": "active"
                              }
                              """
            },
            MaterialGet = new ErpEndpointConfigurationDto
            {
                IsEnabled = false,
                HttpMethod = "GET",
                HeadersJson = "{}",
                QueryParametersJson = "{}",
                MappingJson = """
                              {
                                "code": "code",
                                "name": "name",
                                "material_type": "material_type",
                                "external_id": "id",
                                "is_active": "active"
                              }
                              """
            },
            TransactionPost = new ErpEndpointConfigurationDto
            {
                IsEnabled = false,
                EndpointUrl = string.Empty,
                HttpMethod = "POST",
                HeadersJson = "{}",
                QueryParametersJson = "{}",
                MappingJson = JsonSerializer.Serialize(ErpTransactionPayloadBuilder.DefaultTransactionMapping(), ErpJsonHelper.JsonOptions)
            }
        };
    }

    private Result EnsureSuperAdmin()
    {
        var currentUser = _userContext.GetCurrentUser();
        return ErpAuthorizationPolicy.CanConfigure(currentUser)
            ? Result.Success()
            : Result.Failure("Only Super Admin can manage ERP integration settings.");
    }

    private int? GetCurrentUserId()
    {
        var currentUser = _userContext.GetCurrentUser();
        return currentUser.UserId > 0 ? currentUser.UserId : null;
    }

    private static string BuildAuditSummary(ErpIntegrationProfile profile)
    {
        return JsonSerializer.Serialize(new
        {
            profile.Id,
            profile.Name,
            profile.IsEnabled,
            profile.IsActive,
            profile.SupplierGetEnabled,
            profile.MaterialGetEnabled,
            profile.TransactionPostEnabled,
            profile.SupplierInboundProtocol,
            profile.MaterialInboundProtocol,
            profile.OdooBaseUrl,
            profile.OdooDatabase,
            profile.OdooUsername,
            profile.SupplierModel,
            profile.SupplierDomainJson,
            profile.SupplierExternalIdField,
            profile.SupplierCodeField,
            profile.SupplierNameField,
            profile.SupplierActiveField,
            profile.SupplierIncludeInactive,
            profile.MaterialModel,
            profile.MaterialDomainJson,
            profile.MaterialExternalIdField,
            profile.MaterialCodeField,
            profile.MaterialNameField,
            profile.MaterialActiveField,
            profile.MaterialIncludeInactive,
            HasApiKey = !string.IsNullOrWhiteSpace(profile.EncryptedApiKey),
            HasOdooCredential = !string.IsNullOrWhiteSpace(profile.EncryptedOdooCredential)
        });
    }

    private async Task AddAuditAsync(
        string actionType,
        string description,
        string safeDetails,
        CancellationToken cancellationToken)
    {
        await _auditTrailRepository.AddAsync(new AuditTrail(
            GetCurrentUserId(),
            actionType,
            description,
            null,
            safeDetails),
            cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static ErpInboundProtocol GetInboundProtocol(ErpIntegrationProfile profile, ErpEndpointKind endpointKind)
    {
        return endpointKind switch
        {
            ErpEndpointKind.SupplierGet => profile.SupplierInboundProtocol,
            ErpEndpointKind.MaterialGet => profile.MaterialInboundProtocol,
            _ => ErpInboundProtocol.RestApi
        };
    }

    private static IReadOnlyDictionary<string, string?> ToPreviewRow(ErpMasterDataRecordDto record)
    {
        return new Dictionary<string, string?>
        {
            ["external_id"] = record.ExternalId,
            ["code"] = record.Code,
            ["name"] = record.Name,
            ["is_active"] = record.IsActive.ToString(),
            ["material_type"] = record.MaterialType
        };
    }

    private static OdooInboundConfigurationDto MapOdoo(
        string model,
        string domainJson,
        string externalIdField,
        string codeField,
        string nameField,
        string activeField,
        bool includeInactive)
    {
        return new OdooInboundConfigurationDto
        {
            Model = model,
            DomainJson = domainJson,
            ExternalIdField = externalIdField,
            CodeField = codeField,
            NameField = nameField,
            ActiveField = activeField,
            IncludeInactive = includeInactive
        };
    }

    private static OdooInboundConfigurationDto WithOdooDefaults(OdooInboundConfigurationDto value, bool isSupplier)
    {
        return new OdooInboundConfigurationDto
        {
            Model = string.IsNullOrWhiteSpace(value.Model) ? (isSupplier ? "res.partner" : "product.product") : value.Model.Trim(),
            DomainJson = string.IsNullOrWhiteSpace(value.DomainJson) ? (isSupplier ? "[[\"supplier_rank\",\">\",0]]" : "[]") : value.DomainJson.Trim(),
            ExternalIdField = string.IsNullOrWhiteSpace(value.ExternalIdField) ? "id" : value.ExternalIdField.Trim(),
            CodeField = string.IsNullOrWhiteSpace(value.CodeField) ? (isSupplier ? "x_studio_reference" : "default_code") : value.CodeField.Trim(),
            NameField = string.IsNullOrWhiteSpace(value.NameField) ? "name" : value.NameField.Trim(),
            ActiveField = string.IsNullOrWhiteSpace(value.ActiveField) ? "active" : value.ActiveField.Trim(),
            IncludeInactive = value.IncludeInactive
        };
    }

    private static void ValidateOdooConnection(List<ErpValidationIssueDto> issues, SaveErpProfileRequest request)
    {
        if (!Uri.TryCreate(request.OdooBaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, nameof(request.OdooBaseUrl), "Odoo Base URL must be an absolute HTTP or HTTPS URL."));
        else if (uri.Scheme != "https")
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Warning, nameof(request.OdooBaseUrl), "HTTPS is strongly recommended for Odoo authentication."));

        AddRequired(issues, nameof(request.OdooDatabase), request.OdooDatabase, "Odoo database is required.");
        AddRequired(issues, nameof(request.OdooUsername), request.OdooUsername, "Odoo username is required.");
    }

    private static void ValidateOdooMapping(List<ErpValidationIssueDto> issues, string label, OdooInboundConfigurationDto mapping)
    {
        AddRequired(issues, $"{label} model", mapping.Model, $"Odoo {label} model is required.");
        AddRequired(issues, $"{label} external ID field", mapping.ExternalIdField, $"Odoo {label} external ID field is required.");
        AddRequired(issues, $"{label} code field", mapping.CodeField, $"Odoo {label} code field is required.");
        AddRequired(issues, $"{label} name field", mapping.NameField, $"Odoo {label} name field is required.");
        AddRequired(issues, $"{label} active field", mapping.ActiveField, $"Odoo {label} active field is required.");

        try
        {
            _ = NormalizeDomainJson(mapping.DomainJson);
        }
        catch (JsonException)
        {
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, $"{label} domain", $"Odoo {label} domain must be valid JSON array data."));
        }
        catch (ArgumentException ex)
        {
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, $"{label} domain", ex.Message));
        }
    }

    private static string NormalizeDomainJson(string? json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("Odoo domain must be a JSON array.");

        ValidateDomainData(document.RootElement, 0);
        return JsonSerializer.Serialize(document.RootElement, ErpJsonHelper.JsonOptions);
    }

    private static void ValidateDomainData(JsonElement element, int depth)
    {
        if (depth > 16)
            throw new ArgumentException("Odoo domain exceeds the maximum nesting depth.");
        if (element.ValueKind is JsonValueKind.Object or JsonValueKind.Undefined)
            throw new ArgumentException("Odoo domain may contain only JSON arrays and scalar values.");
        if (element.ValueKind != JsonValueKind.Array)
            return;

        foreach (var child in element.EnumerateArray())
            ValidateDomainData(child, depth + 1);
    }

    private static void AddRequired(List<ErpValidationIssueDto> issues, string field, string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, field, message));
    }

    private static void ValidateRange(
        List<ErpValidationIssueDto> issues,
        string field,
        int value,
        int min,
        int max,
        string message)
    {
        if (value < min || value > max)
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, field, message));
    }

    private static void ValidateEndpoint(
        List<ErpValidationIssueDto> issues,
        string field,
        ErpEndpointConfigurationDto endpoint,
        string expectedMethod)
    {
        if (!endpoint.IsEnabled)
            return;

        if (!Uri.TryCreate(endpoint.EndpointUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, field, $"{field} endpoint must be an absolute HTTP or HTTPS URL."));
        }

        if (!string.Equals(endpoint.HttpMethod, expectedMethod, StringComparison.OrdinalIgnoreCase))
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, field, $"{field} method must be {expectedMethod}."));
    }

    private static void ValidateTransactionMapping(
        List<ErpValidationIssueDto> issues,
        ErpEndpointConfigurationDto endpoint)
    {
        if (!endpoint.IsEnabled)
            return;

        Dictionary<string, string> mapping;
        try
        {
            mapping = ErpJsonHelper.ParseStringMap(endpoint.MappingJson);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Reported by ValidateJson.
            return;
        }

        // An empty mapping falls back to the default mapping at runtime (net_weight -> FinalNetWeightKilograms).
        if (mapping.Count == 0)
            return;

        issues.AddRange(ErpTransactionMappingValidator.Validate(mapping, ErpOutboundFieldCatalog.FieldNames));
    }

    private static void ValidateJson(List<ErpValidationIssueDto> issues, string field, string? json)
    {
        try
        {
            ErpJsonHelper.NormalizeObjectJson(json);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            issues.Add(new ErpValidationIssueDto(ErpValidationSeverity.Error, field, $"{field} must be a valid JSON object."));
        }
    }
}

file static class ErpProfileDtoExportExtensions
{
    public static ErpProfileDto WithSecretRemoved(this ErpProfileDto profile)
    {
        return new ErpProfileDto
        {
            Id = 0,
            Name = profile.Name,
            IsEnabled = profile.IsEnabled,
            IsActive = profile.IsActive,
            ApiKeyHeaderName = profile.ApiKeyHeaderName,
            HasApiKey = false,
            HasOdooCredential = false,
            OdooBaseUrl = profile.OdooBaseUrl,
            OdooDatabase = profile.OdooDatabase,
            OdooUsername = profile.OdooUsername,
            ContentType = profile.ContentType,
            RequestTimeoutSeconds = profile.RequestTimeoutSeconds,
            WorkerPollingSeconds = profile.WorkerPollingSeconds,
            ProcessingRecoveryMinutes = profile.ProcessingRecoveryMinutes,
            MaxRetryCount = profile.MaxRetryCount,
            RetryDelay1Seconds = profile.RetryDelay1Seconds,
            RetryDelay2Seconds = profile.RetryDelay2Seconds,
            RetryDelay3Seconds = profile.RetryDelay3Seconds,
            RetryDelay4Seconds = profile.RetryDelay4Seconds,
            OptionalFieldBehavior = profile.OptionalFieldBehavior,
            OutboundDateTimeFormat = profile.OutboundDateTimeFormat,
            DefaultMaterialType = profile.DefaultMaterialType,
            SupplierInboundProtocol = profile.SupplierInboundProtocol,
            MaterialInboundProtocol = profile.MaterialInboundProtocol,
            OdooSupplier = profile.OdooSupplier,
            OdooMaterial = profile.OdooMaterial,
            SupplierGet = profile.SupplierGet,
            MaterialGet = profile.MaterialGet,
            TransactionPost = profile.TransactionPost
        };
    }
}
