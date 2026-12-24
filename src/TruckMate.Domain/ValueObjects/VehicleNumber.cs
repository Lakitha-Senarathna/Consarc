namespace TruckMate.Domain.ValueObjects;

public sealed class VehicleNumber : IEquatable<VehicleNumber>
{
    public string Value { get; }

    public VehicleNumber(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Vehicle number is required.", nameof(value));

        Value = Normalize(value);
    }

    public static string Normalize(string value)
    {
        return value.Trim().ToUpperInvariant();
    }

    public bool Equals(VehicleNumber? other)
    {
        return other is not null && Value == other.Value;
    }

    public override bool Equals(object? obj)
    {
        return obj is VehicleNumber other && Equals(other);
    }

    public override int GetHashCode()
    {
        return Value.GetHashCode();
    }

    public override string ToString()
    {
        return Value;
    }

    public static implicit operator string(VehicleNumber vehicleNumber) => vehicleNumber.Value;
}