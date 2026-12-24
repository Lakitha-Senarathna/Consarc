using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class ErpIntegrationProfile : AuditableEntity<int>
{
    public string Name { get; private set; } = string.Empty;
    public bool IsEnabled { get; private set; }
    public bool IsActive { get; private set; }
    public bool SupplierGetEnabled { get; private set; } = true;
    public bool MaterialGetEnabled { get; private set; } = true;
    public bool TransactionPostEnabled { get; private set; } = true;
    public ErpInboundProtocol SupplierInboundProtocol { get; private set; } = ErpInboundProtocol.RestApi;
    public ErpInboundProtocol MaterialInboundProtocol { get; private set; } = ErpInboundProtocol.RestApi;
    public string? SupplierGetEndpoint { get; private set; }
    public string? MaterialGetEndpoint { get; private set; }
    public string? TransactionPostEndpoint { get; private set; }
    public string SupplierHttpMethod { get; private set; } = "GET";
    public string MaterialHttpMethod { get; private set; } = "GET";
    public string TransactionHttpMethod { get; private set; } = "POST";
    public string ContentType { get; private set; } = "application/json";
    public string ApiKeyHeaderName { get; private set; } = "x-api-key";
    public string? EncryptedApiKey { get; private set; }
    public int RequestTimeoutSeconds { get; private set; } = 30;
    public int WorkerPollingSeconds { get; private set; } = 30;
    public int ProcessingRecoveryMinutes { get; private set; } = 5;
    public int MaxRetryCount { get; private set; } = 4;
    public int RetryDelay1Seconds { get; private set; } = 60;
    public int RetryDelay2Seconds { get; private set; } = 300;
    public int RetryDelay3Seconds { get; private set; } = 900;
    public int RetryDelay4Seconds { get; private set; } = 1800;
    public string? SupplierResponseMappingJson { get; private set; }
    public string? MaterialResponseMappingJson { get; private set; }
    public string? TransactionRequestMappingJson { get; private set; }
    public string? SupplierHeadersJson { get; private set; }
    public string? MaterialHeadersJson { get; private set; }
    public string? TransactionHeadersJson { get; private set; }
    public string? SupplierQueryParametersJson { get; private set; }
    public string? MaterialQueryParametersJson { get; private set; }
    public string? OdooBaseUrl { get; private set; }
    public string? OdooDatabase { get; private set; }
    public string? OdooUsername { get; private set; }
    public string? EncryptedOdooCredential { get; private set; }
    public string SupplierModel { get; private set; } = "res.partner";
    public string SupplierDomainJson { get; private set; } = "[[\"supplier_rank\",\">\",0]]";
    public string SupplierExternalIdField { get; private set; } = "id";
    public string SupplierCodeField { get; private set; } = "x_studio_reference";
    public string SupplierNameField { get; private set; } = "name";
    public string SupplierActiveField { get; private set; } = "active";
    public bool SupplierIncludeInactive { get; private set; } = true;
    public string MaterialModel { get; private set; } = "product.product";
    public string MaterialDomainJson { get; private set; } = "[]";
    public string MaterialExternalIdField { get; private set; } = "id";
    public string MaterialCodeField { get; private set; } = "default_code";
    public string MaterialNameField { get; private set; } = "name";
    public string MaterialActiveField { get; private set; } = "active";
    public bool MaterialIncludeInactive { get; private set; } = true;
    public string OutboundDateTimeFormat { get; private set; } = "yyyy-MM-dd HH:mm:ss";
    public string? DefaultMaterialType { get; private set; }
    public OptionalFieldBehavior OptionalFieldBehavior { get; private set; } = OptionalFieldBehavior.Omit;
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    private ErpIntegrationProfile() { }

    private ErpIntegrationProfile(string name, bool isEnabled, bool isActive, DateTime? createdAt)
    {
        SetName(name);
        IsEnabled = isEnabled;
        IsActive = isActive;
        SetCreated(createdAt: createdAt ?? DateTime.Now);
    }

    public static ErpIntegrationProfile Create(string name, bool isEnabled = false, bool isActive = false, DateTime? createdAt = null)
    {
        return new ErpIntegrationProfile(name, isEnabled, isActive, createdAt);
    }

    public void ConfigureRetryPolicy(
        int maxRetryCount,
        int retryDelay1Seconds,
        int retryDelay2Seconds,
        int retryDelay3Seconds,
        int retryDelay4Seconds)
    {
        if (maxRetryCount < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRetryCount));

        ValidatePositive(retryDelay1Seconds, nameof(retryDelay1Seconds));
        ValidatePositive(retryDelay2Seconds, nameof(retryDelay2Seconds));
        ValidatePositive(retryDelay3Seconds, nameof(retryDelay3Seconds));
        ValidatePositive(retryDelay4Seconds, nameof(retryDelay4Seconds));

        MaxRetryCount = maxRetryCount;
        RetryDelay1Seconds = retryDelay1Seconds;
        RetryDelay2Seconds = retryDelay2Seconds;
        RetryDelay3Seconds = retryDelay3Seconds;
        RetryDelay4Seconds = retryDelay4Seconds;
    }

    public void UpdateCore(
        string name,
        bool isEnabled,
        bool isActive,
        string apiKeyHeaderName,
        string contentType,
        OptionalFieldBehavior optionalFieldBehavior,
        string outboundDateTimeFormat,
        string? defaultMaterialType)
    {
        SetName(name);
        SetApiKeyHeaderName(apiKeyHeaderName);
        SetContentType(contentType);
        SetOutboundDateTimeFormat(outboundDateTimeFormat);

        IsEnabled = isEnabled;
        IsActive = isActive;
        OptionalFieldBehavior = optionalFieldBehavior;
        DefaultMaterialType = NormalizeOptional(defaultMaterialType);
        SetModified();
    }

    public void ConfigureSupplierEndpoint(
        bool isEnabled,
        string? endpoint,
        string httpMethod,
        string? headersJson,
        string? queryParametersJson,
        string? responseMappingJson)
    {
        SupplierGetEnabled = isEnabled;
        SupplierGetEndpoint = NormalizeOptional(endpoint);
        SupplierHttpMethod = NormalizeHttpMethod(httpMethod, nameof(httpMethod), "GET");
        SupplierHeadersJson = NormalizeOptional(headersJson);
        SupplierQueryParametersJson = NormalizeOptional(queryParametersJson);
        SupplierResponseMappingJson = NormalizeOptional(responseMappingJson);
        SetModified();
    }

    public void ConfigureMaterialEndpoint(
        bool isEnabled,
        string? endpoint,
        string httpMethod,
        string? headersJson,
        string? queryParametersJson,
        string? responseMappingJson)
    {
        MaterialGetEnabled = isEnabled;
        MaterialGetEndpoint = NormalizeOptional(endpoint);
        MaterialHttpMethod = NormalizeHttpMethod(httpMethod, nameof(httpMethod), "GET");
        MaterialHeadersJson = NormalizeOptional(headersJson);
        MaterialQueryParametersJson = NormalizeOptional(queryParametersJson);
        MaterialResponseMappingJson = NormalizeOptional(responseMappingJson);
        SetModified();
    }

    public void ConfigureInboundProtocols(
        ErpInboundProtocol supplierProtocol,
        ErpInboundProtocol materialProtocol)
    {
        ValidateInboundProtocol(supplierProtocol, nameof(supplierProtocol));
        ValidateInboundProtocol(materialProtocol, nameof(materialProtocol));
        SupplierInboundProtocol = supplierProtocol;
        MaterialInboundProtocol = materialProtocol;
        SetModified();
    }

    public void ConfigureOdooConnection(string? baseUrl, string? database, string? username)
    {
        OdooBaseUrl = NormalizeOptional(baseUrl);
        OdooDatabase = NormalizeOptional(database);
        OdooUsername = NormalizeOptional(username);
        SetModified();
    }

    public void ConfigureOdooSupplier(
        string model,
        string domainJson,
        string externalIdField,
        string codeField,
        string nameField,
        string activeField,
        bool includeInactive)
    {
        SupplierModel = NormalizeRequired(model, nameof(model));
        SupplierDomainJson = NormalizeRequired(domainJson, nameof(domainJson));
        SupplierExternalIdField = NormalizeRequired(externalIdField, nameof(externalIdField));
        SupplierCodeField = NormalizeRequired(codeField, nameof(codeField));
        SupplierNameField = NormalizeRequired(nameField, nameof(nameField));
        SupplierActiveField = NormalizeRequired(activeField, nameof(activeField));
        SupplierIncludeInactive = includeInactive;
        SetModified();
    }

    public void ConfigureOdooMaterial(
        string model,
        string domainJson,
        string externalIdField,
        string codeField,
        string nameField,
        string activeField,
        bool includeInactive)
    {
        MaterialModel = NormalizeRequired(model, nameof(model));
        MaterialDomainJson = NormalizeRequired(domainJson, nameof(domainJson));
        MaterialExternalIdField = NormalizeRequired(externalIdField, nameof(externalIdField));
        MaterialCodeField = NormalizeRequired(codeField, nameof(codeField));
        MaterialNameField = NormalizeRequired(nameField, nameof(nameField));
        MaterialActiveField = NormalizeRequired(activeField, nameof(activeField));
        MaterialIncludeInactive = includeInactive;
        SetModified();
    }

    public void StoreEncryptedOdooCredential(string? encryptedCredential)
    {
        EncryptedOdooCredential = NormalizeOptional(encryptedCredential);
        SetModified();
    }

    public void ConfigureTransactionEndpoint(
        bool isEnabled,
        string? endpoint,
        string httpMethod,
        string? headersJson,
        string? requestMappingJson)
    {
        TransactionPostEnabled = isEnabled;
        TransactionPostEndpoint = NormalizeOptional(endpoint);
        TransactionHttpMethod = NormalizeHttpMethod(httpMethod, nameof(httpMethod), "POST");
        TransactionHeadersJson = NormalizeOptional(headersJson);
        TransactionRequestMappingJson = NormalizeOptional(requestMappingJson);
        SetModified();
    }

    public void StoreEncryptedApiKey(string? encryptedApiKey)
    {
        EncryptedApiKey = NormalizeOptional(encryptedApiKey);
        SetModified();
    }

    public void ConfigureTimeouts(int requestTimeoutSeconds, int workerPollingSeconds, int processingRecoveryMinutes)
    {
        ValidatePositive(requestTimeoutSeconds, nameof(requestTimeoutSeconds));
        ValidatePositive(workerPollingSeconds, nameof(workerPollingSeconds));
        ValidatePositive(processingRecoveryMinutes, nameof(processingRecoveryMinutes));

        RequestTimeoutSeconds = requestTimeoutSeconds;
        WorkerPollingSeconds = workerPollingSeconds;
        ProcessingRecoveryMinutes = processingRecoveryMinutes;
    }

    public void Activate()
    {
        IsActive = true;
        SetModified();
    }

    public void Deactivate()
    {
        IsActive = false;
        SetModified();
    }

    private void SetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("ERP integration profile name is required.", nameof(name));

        Name = name.Trim();
    }

    private static void ValidatePositive(int value, string paramName)
    {
        if (value <= 0)
            throw new ArgumentOutOfRangeException(paramName);
    }

    private void SetApiKeyHeaderName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("API key header name is required.", nameof(value));

        ApiKeyHeaderName = value.Trim();
    }

    private void SetContentType(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Content type is required.", nameof(value));

        ContentType = value.Trim();
    }

    private void SetOutboundDateTimeFormat(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Outbound date/time format is required.", nameof(value));

        OutboundDateTimeFormat = value.Trim();
    }

    private static string NormalizeHttpMethod(string value, string paramName, string expectedMethod)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("HTTP method is required.", paramName);

        var normalized = value.Trim().ToUpperInvariant();
        if (!string.Equals(normalized, expectedMethod, StringComparison.Ordinal))
            throw new ArgumentException($"{expectedMethod} is the only supported method for this endpoint.", paramName);

        return normalized;
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string NormalizeRequired(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Value is required.", paramName);

        return value.Trim();
    }

    private static void ValidateInboundProtocol(ErpInboundProtocol protocol, string paramName)
    {
        if (!Enum.IsDefined(protocol))
            throw new ArgumentOutOfRangeException(paramName);
    }
}
