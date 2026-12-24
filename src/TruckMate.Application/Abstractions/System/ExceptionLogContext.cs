namespace TruckMate.Application.Abstractions.System;

public sealed class ExceptionLogContext
{
    private readonly Dictionary<string, string> _properties = new(StringComparer.OrdinalIgnoreCase);

    public string? MethodName { get; init; }
    public string? TransactionNumber { get; init; }
    public string? VehicleNumber { get; init; }
    public int? UserId { get; init; }
    public string? Username { get; init; }

    public IReadOnlyDictionary<string, string> Properties => _properties;

    public ExceptionLogContext Add(string key, object? value)
    {
        if (string.IsNullOrWhiteSpace(key) || value is null)
            return this;

        var text = value.ToString();
        if (!string.IsNullOrWhiteSpace(text))
            _properties[key.Trim()] = text.Trim();

        return this;
    }
}
