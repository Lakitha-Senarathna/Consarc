using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>One HTTP call to the ERP. The key is the plain API key (memory only, never logged or stored).</summary>
public sealed class GatePassHttpRequest
{
    public string Method { get; init; } = "GET";
    public string Url { get; init; } = string.Empty;
    public string? Body { get; init; }
    public string? ApiKey { get; init; }
    public string? IdempotencyKey { get; init; }
    public int TimeoutSeconds { get; init; } = 20;
}

public sealed class GatePassHttpResponse
{
    /// <summary>Null when no HTTP response arrived (offline, DNS, timeout, connection reset).</summary>
    public int? StatusCode { get; init; }
    public string? Body { get; init; }
    public string? ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
    public TimeSpan? RetryAfter { get; init; }
    public TimeSpan Elapsed { get; init; }

    public bool IsTransportFailure => StatusCode is null;
    public bool IsSuccessStatus => StatusCode is >= 200 and < 300;
}

/// <summary>The only place that talks HTTP to the ERP. Faked in tests, so the suite never needs a real ERP.</summary>
public interface IGatePassApiClient
{
    Task<GatePassHttpResponse> SendAsync(GatePassHttpRequest request, CancellationToken cancellationToken = default);
}

public interface IGatePassSettingsRepository
{
    /// <summary>Tracked row for updates (null when never configured).</summary>
    Task<ErpGatePassSettings?> GetForUpdateAsync(CancellationToken cancellationToken = default);

    /// <summary>Fresh, untracked copy for reading (never stale in long-lived UI scopes).</summary>
    Task<ErpGatePassSettings?> GetReadOnlyAsync(CancellationToken cancellationToken = default);

    Task AddAsync(ErpGatePassSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>Short-lived, single-use proof that the server verified a Gate Pass for one vehicle.</summary>
public interface IGatePassVerificationStore
{
    void Register(GatePassVerification verification);

    /// <summary>The verification when it exists, has not expired and was not used. Does not consume it.</summary>
    GatePassVerification? Peek(Guid id);

    /// <summary>Marks it used. False when it does not exist, expired or was already used.</summary>
    bool TryConsume(Guid id);

    void Invalidate(Guid id);
}
