using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Tests.Features.Erp.GatePass;

/// <summary>An in-memory ERP: records every request and answers from a handler, so no test needs a real ERP.</summary>
internal sealed class FakeGatePassApiClient : IGatePassApiClient
{
    private readonly object _gate = new();
    private readonly List<GatePassHttpRequest> _requests = new();

    public Func<GatePassHttpRequest, GatePassHttpResponse> Handler { get; set; } =
        _ => new GatePassHttpResponse { StatusCode = 404, Body = "{}" };

    public IReadOnlyList<GatePassHttpRequest> Requests
    {
        get
        {
            lock (_gate)
                return _requests.ToArray();
        }
    }

    public Task<GatePassHttpResponse> SendAsync(GatePassHttpRequest request, CancellationToken cancellationToken = default)
    {
        lock (_gate)
            _requests.Add(request);

        return Task.FromResult(Handler(request));
    }

    public static GatePassHttpResponse Json(int status, string body, TimeSpan? retryAfter = null) =>
        new() { StatusCode = status, Body = body, RetryAfter = retryAfter };

    public static GatePassHttpResponse Offline() =>
        new() { ErrorType = "HttpRequestException", ErrorMessage = "connection refused" };
}

internal sealed class FixedClock : IDateTimeProvider
{
    public FixedClock(DateTime now) => Now = now;

    public DateTime Now { get; set; }

    public DateTime UtcNow => Now;

    public void Advance(TimeSpan by) => Now += by;
}

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class PassThroughProtector : ISecretProtector
{
    public string Protect(string plainText) => "protected:" + plainText;

    public string Unprotect(string protectedText) => protectedText.StartsWith("protected:", StringComparison.Ordinal)
        ? protectedText["protected:".Length..]
        : throw new System.Security.Cryptography.CryptographicException("not protected by this test protector");
}

internal static class GatePassTestKit
{
    public const string BaseUrl = "https://erp.example.test/api/weighbridge/v1";
    public const string ApiKey = "test-api-key-123";

    public static ErpGatePassSettings Settings(
        bool enabled = true,
        GatePassConfiguration? configuration = null,
        string? baseUrl = BaseUrl,
        string? apiKey = ApiKey,
        DateTime? now = null)
    {
        var moment = now ?? new DateTime(2026, 11, 18, 8, 0, 0);
        var settings = ErpGatePassSettings.Create((configuration ?? GatePassConfiguration.Default()).ToJson(), moment);
        settings.Update(enabled, baseUrl, null, (configuration ?? GatePassConfiguration.Default()).ToJson(), "test", moment);
        if (apiKey is not null)
            settings.StoreEncryptedApiKey(new PassThroughProtector().Protect(apiKey), "test", moment);
        return settings;
    }

    public static Mock<IGatePassSettingsRepository> SettingsRepository(ErpGatePassSettings? settings)
    {
        var repository = new Mock<IGatePassSettingsRepository>();
        repository.Setup(x => x.GetReadOnlyAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);
        repository.Setup(x => x.GetForUpdateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);
        return repository;
    }

    public static IUserContext User(int roleId = 4, int userId = 7)
    {
        var context = new Mock<IUserContext>();
        context.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            UserId = userId,
            Username = "user" + userId,
            RoleId = roleId,
            IsAuthenticated = true
        });
        return context.Object;
    }

    public static GatePassLookupService LookupService(
        FakeGatePassApiClient client,
        ErpGatePassSettings? settings,
        IGatePassVerificationStore? store = null,
        IWeighTransactionRepository? transactions = null,
        IUserContext? user = null) =>
        new(
            SettingsRepository(settings).Object,
            client,
            new PassThroughProtector(),
            store ?? new GatePassVerificationStore(),
            transactions ?? Mock.Of<IWeighTransactionRepository>(),
            user ?? User(),
            new FixedClock(new DateTime(2026, 11, 18, 9, 0, 0)));

    public static string Query(GatePassHttpRequest request, string name)
    {
        var query = new Uri(request.Url).Query.TrimStart('?');
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (string.Equals(Uri.UnescapeDataString(parts[0]), name, StringComparison.Ordinal))
                return Uri.UnescapeDataString(parts.Length > 1 ? parts[1] : string.Empty);
        }

        return string.Empty;
    }
}
