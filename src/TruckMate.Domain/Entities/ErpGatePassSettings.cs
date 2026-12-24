using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

/// <summary>
/// The single ERP Gate Pass integration configuration row. The connection (base URL, protected API key) is read live by the
/// sender; everything that shapes requests and responses (endpoints, JSON mappings, flow mapping, retry policy) is the typed
/// <see cref="ConfigJson"/> document whose <see cref="Version"/> increases on every save. Queued jobs keep a snapshot of the
/// version they were built with.
/// </summary>
public sealed class ErpGatePassSettings : AuditableEntity<int>
{
    public bool IsEnabled { get; private set; }
    public string? BaseUrl { get; private set; }
    public string? EncryptedApiKey { get; private set; }
    public DateTime? ApiKeyExpiresOn { get; private set; }
    public int Version { get; private set; }
    public string ConfigJson { get; private set; } = "{}";
    public DateTime? LastTestAtUtc { get; private set; }
    public bool? LastTestSucceeded { get; private set; }
    public string? LastTestMessage { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    private ErpGatePassSettings() { }

    public static ErpGatePassSettings Create(string configJson, DateTime now)
    {
        var settings = new ErpGatePassSettings { Version = 1 };
        settings.ConfigJson = Require(configJson);
        settings.SetCreated(createdAt: now);
        return settings;
    }

    public void Update(
        bool isEnabled,
        string? baseUrl,
        DateTime? apiKeyExpiresOn,
        string configJson,
        string? modifiedBy,
        DateTime now)
    {
        var json = Require(configJson);
        var changedConfig = !string.Equals(json, ConfigJson, StringComparison.Ordinal);

        IsEnabled = isEnabled;
        BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? null : baseUrl.Trim();
        ApiKeyExpiresOn = apiKeyExpiresOn;
        ConfigJson = json;
        if (changedConfig)
            Version++;

        SetModified(modifiedBy, now);
    }

    public void StoreEncryptedApiKey(string? encryptedApiKey, string? modifiedBy, DateTime now)
    {
        EncryptedApiKey = string.IsNullOrWhiteSpace(encryptedApiKey) ? null : encryptedApiKey.Trim();
        SetModified(modifiedBy, now);
    }

    public void RecordTest(bool succeeded, string? message, DateTime now)
    {
        LastTestAtUtc = now;
        LastTestSucceeded = succeeded;
        LastTestMessage = string.IsNullOrWhiteSpace(message)
            ? null
            : message.Length <= 1000 ? message : message[..1000];
    }

    private static string Require(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Configuration is required.", nameof(value));

        return value;
    }
}
