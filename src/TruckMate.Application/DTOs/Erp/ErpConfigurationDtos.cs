using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Erp;

public enum ErpEndpointKind
{
    SupplierGet = 1,
    MaterialGet = 2,
    TransactionPost = 3
}

public enum ErpValidationSeverity
{
    Error = 1,
    Warning = 2
}

public sealed class ErpHeaderEntryDto
{
    public string Name { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

public sealed class ErpEndpointConfigurationDto
{
    public bool IsEnabled { get; init; }
    public string EndpointUrl { get; init; } = string.Empty;
    public string HttpMethod { get; init; } = string.Empty;
    public string HeadersJson { get; init; } = "{}";
    public string QueryParametersJson { get; init; } = "{}";
    public string MappingJson { get; init; } = "{}";
}

public sealed class OdooInboundConfigurationDto
{
    public string Model { get; init; } = string.Empty;
    public string DomainJson { get; init; } = "[]";
    public string ExternalIdField { get; init; } = "id";
    public string CodeField { get; init; } = string.Empty;
    public string NameField { get; init; } = "name";
    public string ActiveField { get; init; } = "active";
    public bool IncludeInactive { get; init; } = true;
}

public sealed class ErpProfileDto
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public bool IsActive { get; init; }
    public string ApiKeyHeaderName { get; init; } = "x-api-key";
    public bool HasApiKey { get; init; }
    public bool HasOdooCredential { get; init; }
    public string OdooBaseUrl { get; init; } = string.Empty;
    public string OdooDatabase { get; init; } = string.Empty;
    public string OdooUsername { get; init; } = string.Empty;
    public string ContentType { get; init; } = "application/json";
    public int RequestTimeoutSeconds { get; init; } = 30;
    public int WorkerPollingSeconds { get; init; } = 30;
    public int ProcessingRecoveryMinutes { get; init; } = 5;
    public int MaxRetryCount { get; init; } = 4;
    public int RetryDelay1Seconds { get; init; } = 60;
    public int RetryDelay2Seconds { get; init; } = 300;
    public int RetryDelay3Seconds { get; init; } = 900;
    public int RetryDelay4Seconds { get; init; } = 1800;
    public string OutboundDateTimeFormat { get; init; } = "yyyy-MM-dd HH:mm:ss";
    public string? DefaultMaterialType { get; init; }
    public OptionalFieldBehavior OptionalFieldBehavior { get; init; } = OptionalFieldBehavior.Omit;
    public ErpEndpointConfigurationDto SupplierGet { get; init; } = new();
    public ErpEndpointConfigurationDto MaterialGet { get; init; } = new();
    public ErpEndpointConfigurationDto TransactionPost { get; init; } = new();
    public ErpInboundProtocol SupplierInboundProtocol { get; init; } = ErpInboundProtocol.RestApi;
    public ErpInboundProtocol MaterialInboundProtocol { get; init; } = ErpInboundProtocol.RestApi;
    public OdooInboundConfigurationDto OdooSupplier { get; init; } = new();
    public OdooInboundConfigurationDto OdooMaterial { get; init; } = new();
}

public sealed class SaveErpProfileRequest
{
    public int? Id { get; init; }
    public string Name { get; init; } = "Default";
    public bool IsEnabled { get; init; }
    public bool IsActive { get; init; } = true;
    public string ApiKeyHeaderName { get; init; } = "x-api-key";
    public string? PlainApiKey { get; init; }
    public bool ClearApiKey { get; init; }
    public string? PlainOdooCredential { get; init; }
    public bool ClearOdooCredential { get; init; }
    public string OdooBaseUrl { get; init; } = string.Empty;
    public string OdooDatabase { get; init; } = string.Empty;
    public string OdooUsername { get; init; } = string.Empty;
    public string ContentType { get; init; } = "application/json";
    public int RequestTimeoutSeconds { get; init; } = 30;
    public int WorkerPollingSeconds { get; init; } = 30;
    public int ProcessingRecoveryMinutes { get; init; } = 5;
    public int MaxRetryCount { get; init; } = 4;
    public int RetryDelay1Seconds { get; init; } = 60;
    public int RetryDelay2Seconds { get; init; } = 300;
    public int RetryDelay3Seconds { get; init; } = 900;
    public int RetryDelay4Seconds { get; init; } = 1800;
    public string OutboundDateTimeFormat { get; init; } = "yyyy-MM-dd HH:mm:ss";
    public string? DefaultMaterialType { get; init; }
    public OptionalFieldBehavior OptionalFieldBehavior { get; init; } = OptionalFieldBehavior.Omit;
    public ErpEndpointConfigurationDto SupplierGet { get; init; } = new();
    public ErpEndpointConfigurationDto MaterialGet { get; init; } = new();
    public ErpEndpointConfigurationDto TransactionPost { get; init; } = new();
    public ErpInboundProtocol SupplierInboundProtocol { get; init; } = ErpInboundProtocol.RestApi;
    public ErpInboundProtocol MaterialInboundProtocol { get; init; } = ErpInboundProtocol.RestApi;
    public OdooInboundConfigurationDto OdooSupplier { get; init; } = new();
    public OdooInboundConfigurationDto OdooMaterial { get; init; } = new();
}

public sealed class ErpValidationIssueDto
{
    public ErpValidationIssueDto(ErpValidationSeverity severity, string field, string message)
    {
        Severity = severity;
        Field = field;
        Message = message;
    }

    public ErpValidationSeverity Severity { get; }
    public string Field { get; }
    public string Message { get; }
}

public sealed class ErpConnectionTestRequest
{
    public ErpEndpointKind EndpointKind { get; init; }
}

public sealed class ErpGetPreviewRequest
{
    public ErpEndpointKind EndpointKind { get; init; }
    public int MaxRows { get; init; } = 10;
}

public sealed class ErpPostPreviewRequest
{
    public long? WeighTransactionId { get; init; }
}

public sealed class ErpTestPostRequest
{
    public string? PayloadJson { get; init; }
    public bool IsExplicitlyConfirmed { get; init; }
}

public sealed class ErpHttpResultDto
{
    public bool IsSuccess { get; init; }
    public int? StatusCode { get; init; }
    public string Method { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> RequestHeaders { get; init; } = new Dictionary<string, string>();
    public string? RequestBody { get; init; }
    public TimeSpan Elapsed { get; init; }
    public string ResponseBodyPreview { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
}

public sealed class ErpGetPreviewResultDto
{
    public ErpHttpResultDto Http { get; init; } = new();
    public IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows { get; init; } = Array.Empty<IReadOnlyDictionary<string, string?>>();
}

public sealed class OdooAuthenticationTestResultDto
{
    public bool IsSuccess { get; init; }
    public long? Uid { get; init; }
    public TimeSpan Elapsed { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class ErpPostPreviewResultDto
{
    public string JsonPayload { get; init; } = "{}";
    public IReadOnlyList<ErpValidationIssueDto> Issues { get; init; } = Array.Empty<ErpValidationIssueDto>();
}

public sealed class ErpConfigurationExportDto
{
    public string Version { get; init; } = "1.0";
    public DateTime ExportedAtUtc { get; init; }
    public ErpProfileDto Profile { get; init; } = new();
}

public sealed class ErpOutboundFieldDefinitionDto
{
    public ErpOutboundFieldDefinitionDto(string fieldName, string displayName, bool isRequired)
    {
        FieldName = fieldName;
        DisplayName = displayName;
        IsRequired = isRequired;
    }

    public string FieldName { get; }
    public string DisplayName { get; }
    public bool IsRequired { get; }
}
