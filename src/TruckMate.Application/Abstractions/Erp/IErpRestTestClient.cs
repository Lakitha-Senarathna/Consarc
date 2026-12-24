using TruckMate.Application.DTOs.Erp;

namespace TruckMate.Application.Abstractions.Erp;

public sealed class ErpRestClientRequest
{
    public required Uri Url { get; init; }
    public required string Method { get; init; }
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public string? ApiKeyHeaderName { get; init; }
    public string? ApiKey { get; init; }
    public string ContentType { get; init; } = "application/json";
    public string? BodyJson { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
}

public interface IErpRestTestClient
{
    Task<ErpHttpResultDto> SendAsync(ErpRestClientRequest request, CancellationToken cancellationToken = default);
}
