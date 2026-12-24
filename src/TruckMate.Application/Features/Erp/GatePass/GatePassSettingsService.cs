using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.GatePass;

public static class GatePassRequestBuilder
{
    /// <summary>Base URL + endpoint path + query parameters, each value URL-encoded.</summary>
    public static string BuildUrl(string baseUrl, GatePassEndpoint endpoint, params (string Name, string Value)[] query)
    {
        var url = baseUrl.Trim().TrimEnd('/') + "/" + endpoint.Path.Trim().TrimStart('/');
        var pairs = query
            .Where(x => !string.IsNullOrWhiteSpace(x.Name) && !string.IsNullOrWhiteSpace(x.Value))
            .Select(x => $"{Uri.EscapeDataString(x.Name)}={Uri.EscapeDataString(x.Value)}")
            .ToArray();

        return pairs.Length == 0 ? url : url + "?" + string.Join("&", pairs);
    }
}

public sealed class GatePassSettingsDto
{
    public bool IsEnabled { get; init; }
    public string? BaseUrl { get; init; }
    public bool HasApiKey { get; init; }
    public DateTime? ApiKeyExpiresOn { get; init; }
    public string? ApiKeyExpiryWarning { get; init; }
    public int Version { get; init; }
    public GatePassConfiguration Configuration { get; init; } = GatePassConfiguration.Default();
    public DateTime? LastTestAtUtc { get; init; }
    public bool? LastTestSucceeded { get; init; }
    public string? LastTestMessage { get; init; }
}

public sealed class GatePassSettingsSaveRequest
{
    public bool IsEnabled { get; init; }
    public string? BaseUrl { get; init; }

    /// <summary>A newly typed key. Null or blank keeps the stored key.</summary>
    public string? NewApiKey { get; init; }

    public bool ClearApiKey { get; init; }
    public DateTime? ApiKeyExpiresOn { get; init; }
    public GatePassConfiguration Configuration { get; init; } = GatePassConfiguration.Default();
}

public sealed class GatePassConnectionTestResult
{
    public bool Succeeded { get; init; }
    public string Message { get; init; } = string.Empty;
    public int? StatusCode { get; init; }
    public long ElapsedMilliseconds { get; init; }
}

/// <summary>Super Admin configuration of the ERP Gate Pass integration, plus the read-only mode check everybody needs.</summary>
public sealed class GatePassSettingsService
{
    public const int ApiKeyWarningDays = 30;

    private readonly IGatePassSettingsRepository _repository;
    private readonly IGatePassApiClient _apiClient;
    private readonly ISecretProtector _secretProtector;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;
    private readonly IDateTimeProvider _dateTimeProvider;

    public GatePassSettingsService(
        IGatePassSettingsRepository repository,
        IGatePassApiClient apiClient,
        ISecretProtector secretProtector,
        IAuditTrailRepository auditTrailRepository,
        IUnitOfWork unitOfWork,
        IUserContext userContext,
        IDateTimeProvider dateTimeProvider)
    {
        _repository = repository;
        _apiClient = apiClient;
        _secretProtector = secretProtector;
        _auditTrailRepository = auditTrailRepository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
        _dateTimeProvider = dateTimeProvider;
    }

    /// <summary>Whether Gate Pass verification is required right now, and whether it can work.</summary>
    public async Task<GatePassModeInfo> GetModeAsync(CancellationToken cancellationToken = default)
    {
        var row = await _repository.GetReadOnlyAsync(cancellationToken);
        return DescribeMode(row);
    }

    internal static GatePassModeInfo DescribeMode(ErpGatePassSettings? row)
    {
        if (row is null || !row.IsEnabled)
            return new GatePassModeInfo { IsEnabled = false, IsConfigured = false, ConfigVersion = row?.Version ?? 0 };

        var problem = FindConfigurationProblem(row);
        return new GatePassModeInfo
        {
            IsEnabled = true,
            IsConfigured = problem is null,
            ConfigurationProblem = problem,
            ConfigVersion = row.Version
        };
    }

    internal static string? FindConfigurationProblem(ErpGatePassSettings row)
    {
        var urlProblem = GatePassConfigurationValidator.ValidateBaseUrl(row.BaseUrl);
        if (urlProblem is not null)
            return "ERP Base URL: " + urlProblem;

        if (string.IsNullOrWhiteSpace(row.EncryptedApiKey))
            return "The ERP API key has not been entered.";

        GatePassConfiguration configuration;
        try
        {
            configuration = GatePassConfiguration.FromJson(row.ConfigJson);
        }
        catch (JsonException)
        {
            return "The stored ERP configuration is unreadable. A Super Admin must save it again.";
        }

        var errors = GatePassConfigurationValidator.Validate(configuration);
        return errors.Count == 0 ? null : "The ERP configuration is not valid: " + errors[0];
    }

    /// <summary>
    /// Start-up step: a stored configuration from an older mapping schema is upgraded and saved (new configuration version,
    /// audit entry). Only values still equal to an old default change; customer-edited values and the API key are untouched.
    /// An unreadable document is left exactly as it is (the mode check reports it). Returns what was changed.
    /// </summary>
    public async Task<IReadOnlyList<string>> UpgradeStoredConfigurationAsync(CancellationToken cancellationToken = default)
    {
        _unitOfWork.ClearChanges();
        var row = await _repository.GetForUpdateAsync(cancellationToken);
        if (row is null)
            return Array.Empty<string>();

        IReadOnlyList<string> notes;
        GatePassConfiguration configuration;
        try
        {
            configuration = GatePassConfiguration.FromJson(row.ConfigJson, out notes);
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }

        if (notes.Count == 0)
            return notes;

        var now = _dateTimeProvider.Now;
        row.Update(row.IsEnabled, row.BaseUrl, row.ApiKeyExpiresOn, configuration.ToJson(), "system", now);
        await _auditTrailRepository.AddAsync(
            new AuditTrail(
                null,
                "ERP_GATEPASS_CONFIG_UPGRADED",
                $"ERP Gate Pass mapping upgraded to schema {GatePassConfiguration.CurrentSchemaVersion} (configuration version {row.Version}).",
                null,
                string.Join(" | ", notes)),
            cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return notes;
    }

    public async Task<Result<GatePassSettingsDto>> GetForEditAsync(CancellationToken cancellationToken = default)
    {
        if (!ErpAuthorizationPolicy.CanConfigure(_userContext.GetCurrentUser()))
            return Result<GatePassSettingsDto>.Failure("Only a Super Admin can view the ERP configuration.");

        var row = await _repository.GetReadOnlyAsync(cancellationToken);
        if (row is null)
        {
            return Result<GatePassSettingsDto>.Success(new GatePassSettingsDto
            {
                Configuration = GatePassConfiguration.Default()
            });
        }

        GatePassConfiguration configuration;
        try
        {
            configuration = GatePassConfiguration.FromJson(row.ConfigJson);
        }
        catch (JsonException)
        {
            configuration = GatePassConfiguration.Default();
        }

        return Result<GatePassSettingsDto>.Success(new GatePassSettingsDto
        {
            IsEnabled = row.IsEnabled,
            BaseUrl = row.BaseUrl,
            HasApiKey = !string.IsNullOrWhiteSpace(row.EncryptedApiKey),
            ApiKeyExpiresOn = row.ApiKeyExpiresOn,
            ApiKeyExpiryWarning = DescribeExpiry(row.ApiKeyExpiresOn),
            Version = row.Version,
            Configuration = configuration,
            LastTestAtUtc = row.LastTestAtUtc,
            LastTestSucceeded = row.LastTestSucceeded,
            LastTestMessage = row.LastTestMessage
        });
    }

    public string? DescribeExpiry(DateTime? expiresOn)
    {
        if (!expiresOn.HasValue)
            return null;

        var days = (expiresOn.Value.Date - _dateTimeProvider.Now.Date).Days;
        if (days < 0)
            return $"The ERP API key expired {-days} day(s) ago. Ask the ERP administrator for a new key.";
        if (days == 0)
            return "The ERP API key expires today.";
        return days <= ApiKeyWarningDays ? $"The ERP API key expires in {days} day(s)." : null;
    }

    public async Task<Result> SaveAsync(GatePassSettingsSaveRequest request, CancellationToken cancellationToken = default)
    {
        var user = _userContext.GetCurrentUser();
        if (!ErpAuthorizationPolicy.CanConfigure(user))
            return Result.Failure("Only a Super Admin can change the ERP configuration.");

        ArgumentNullException.ThrowIfNull(request);

        var errors = GatePassConfigurationValidator.Validate(request.Configuration).ToList();
        var urlProblem = GatePassConfigurationValidator.ValidateBaseUrl(request.BaseUrl);
        if (urlProblem is not null && (request.IsEnabled || !string.IsNullOrWhiteSpace(request.BaseUrl)))
            errors.Insert(0, urlProblem);

        _unitOfWork.ClearChanges();
        var row = await _repository.GetForUpdateAsync(cancellationToken);
        var typedKey = string.IsNullOrWhiteSpace(request.NewApiKey) ? null : request.NewApiKey.Trim();
        var willHaveKey = typedKey is not null || (!request.ClearApiKey && !string.IsNullOrWhiteSpace(row?.EncryptedApiKey));

        if (request.IsEnabled && !willHaveKey)
            errors.Add("Enter the ERP API key before enabling the integration.");

        if (errors.Count > 0)
            return Result.Failure(string.Join(Environment.NewLine, errors));

        var now = _dateTimeProvider.Now;
        var json = request.Configuration.ToJson();
        var wasEnabled = row?.IsEnabled ?? false;

        try
        {
            if (row is null)
            {
                row = ErpGatePassSettings.Create(json, now);
                await _repository.AddAsync(row, cancellationToken);
            }

            row.Update(request.IsEnabled, request.BaseUrl, request.ApiKeyExpiresOn?.Date, json, user.Username, now);

            if (request.ClearApiKey && typedKey is null)
                row.StoreEncryptedApiKey(null, user.Username, now);
            else if (typedKey is not null)
                row.StoreEncryptedApiKey(_secretProtector.Protect(typedKey), user.Username, now);

            // Never log or audit the key itself.
            await _auditTrailRepository.AddAsync(
                new AuditTrail(
                    user.UserId > 0 ? user.UserId : null,
                    "ERP_GATEPASS_SETTINGS_SAVED",
                    $"ERP Gate Pass configuration saved (version {row.Version}).",
                    null,
                    $"Enabled={request.IsEnabled}; WasEnabled={wasEnabled}; KeyChanged={typedKey is not null || request.ClearApiKey}"),
                cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (CryptographicException)
        {
            _unitOfWork.ClearChanges();
            return Result.Failure("The API key could not be protected with Windows data protection. It was not saved.");
        }
    }

    /// <summary>Calls the Ping endpoint with the values on screen (a typed key, otherwise the stored one).</summary>
    public async Task<Result<GatePassConnectionTestResult>> TestConnectionAsync(
        string? baseUrl,
        string? typedApiKey,
        GatePassConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        if (!ErpAuthorizationPolicy.CanConfigure(_userContext.GetCurrentUser()))
            return Result<GatePassConnectionTestResult>.Failure("Only a Super Admin can test the ERP connection.");

        var urlProblem = GatePassConfigurationValidator.ValidateBaseUrl(baseUrl);
        if (urlProblem is not null)
            return Result<GatePassConnectionTestResult>.Failure(urlProblem);

        var endpointErrors = GatePassConfigurationValidator.Validate(configuration);
        if (endpointErrors.Count > 0)
            return Result<GatePassConnectionTestResult>.Failure("Fix the configuration first: " + endpointErrors[0]);

        var row = await _repository.GetReadOnlyAsync(cancellationToken);
        string? apiKey = string.IsNullOrWhiteSpace(typedApiKey) ? null : typedApiKey.Trim();
        if (apiKey is null && !string.IsNullOrWhiteSpace(row?.EncryptedApiKey))
        {
            try
            {
                apiKey = _secretProtector.Unprotect(row.EncryptedApiKey);
            }
            catch (CryptographicException)
            {
                return Result<GatePassConnectionTestResult>.Failure("The stored API key cannot be read on this PC. Enter it again.");
            }
        }

        if (apiKey is null)
            return Result<GatePassConnectionTestResult>.Failure("Enter the ERP API key first.");

        var response = await _apiClient.SendAsync(
            new GatePassHttpRequest
            {
                Method = "GET",
                Url = GatePassRequestBuilder.BuildUrl(baseUrl!, configuration.Endpoints.Ping),
                ApiKey = apiKey,
                TimeoutSeconds = configuration.TimeoutSeconds
            },
            cancellationToken);

        var result = DescribeTest(response);
        await RecordTestAsync(result, cancellationToken);
        return Result<GatePassConnectionTestResult>.Success(result);
    }

    public static GatePassConnectionTestResult DescribeTest(GatePassHttpResponse response)
    {
        string message;
        var ok = response.IsSuccessStatus;
        if (response.IsTransportFailure)
        {
            message = $"The ERP could not be reached: {response.ErrorMessage ?? response.ErrorType ?? "no response"}.";
        }
        else if (ok)
        {
            message = DescribePing(response.Body, out var usable);
            ok = usable;
        }
        else if (response.StatusCode is 401 or 403)
        {
            // A 401 from Odoo is a plain HTML page, not the JSON envelope.
            message = $"The ERP rejected the API key (HTTP {response.StatusCode}). Check the key and its expiry date.";
        }
        else if (response.StatusCode == 404)
        {
            message = "The ERP answered, but the Ping path was not found (HTTP 404). Check the Base URL and Ping endpoint.";
        }
        else
        {
            message = $"The ERP answered with HTTP {response.StatusCode}.";
        }

        return new GatePassConnectionTestResult
        {
            Succeeded = ok,
            Message = message,
            StatusCode = response.StatusCode,
            ElapsedMilliseconds = (long)response.Elapsed.TotalMilliseconds
        };
    }

    /// <summary>Reads the /ping answer: user, company, which flows the key may use, and whether the PC clock agrees.</summary>
    private static string DescribePing(string? body, out bool usable)
    {
        usable = true;
        try
        {
            using var document = JsonDocument.Parse(body ?? string.Empty);
            var root = document.RootElement;
            var user = GatePassJsonPath.GetText(root, "data.user") ?? GatePassJsonPath.GetText(root, "data.login");
            var company = GatePassJsonPath.GetText(root, "data.company");
            var collection = GatePassJsonPath.GetBool(root, "data.capabilities.collection");
            var dispatch = GatePassJsonPath.GetBool(root, "data.capabilities.dispatch");

            var text = new StringBuilder("Connected");
            if (user is not null)
                text.Append(" as ").Append(user);
            if (company is not null)
                text.Append(" (").Append(company).Append(')');
            text.Append('.');

            if (collection.HasValue || dispatch.HasValue)
            {
                text.Append(" Collection: ").Append(collection == true ? "yes" : "no")
                    .Append(", Dispatch: ").Append(dispatch == true ? "yes" : "no").Append('.');
                if (collection != true && dispatch != true)
                {
                    usable = false;
                    text.Append(" This key has no weighbridge access: the Odoo user needs the 'Weighbridge API User' group.");
                }
                else if (dispatch != true)
                {
                    text.Append(" Dispatch Gate Passes will be refused until the Odoo user has the 'Weighbridge API User' group.");
                }
            }

            var serverTime = GatePassJsonPath.GetText(root, "data.server_time_utc");
            if (serverTime is not null &&
                DateTime.TryParse(serverTime, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var erpTime))
            {
                var skew = (DateTime.UtcNow - erpTime).Duration();
                if (skew > TimeSpan.FromMinutes(2))
                    text.Append($" Warning: this PC's clock differs from the ERP by about {Math.Round(skew.TotalMinutes)} minutes.");
            }

            return text.ToString();
        }
        catch (JsonException)
        {
            return "Connected.";
        }
    }

    private async Task RecordTestAsync(GatePassConnectionTestResult result, CancellationToken cancellationToken)
    {
        try
        {
            _unitOfWork.ClearChanges();
            var row = await _repository.GetForUpdateAsync(cancellationToken);
            if (row is null)
                return;

            row.RecordTest(result.Succeeded, result.Message, _dateTimeProvider.Now);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The test result is informational; failing to store it must not hide the result itself.
            _unitOfWork.ClearChanges();
        }
    }

    public Result<GatePassMappingPreview> Preview(GatePassConfiguration configuration, string? sampleJson, string? vehicleNumber)
    {
        if (!ErpAuthorizationPolicy.CanConfigure(_userContext.GetCurrentUser()))
            return Result<GatePassMappingPreview>.Failure("Only a Super Admin can test the ERP mapping.");

        return Result<GatePassMappingPreview>.Success(GatePassMappingEngine.Preview(configuration, sampleJson, vehicleNumber));
    }
}
