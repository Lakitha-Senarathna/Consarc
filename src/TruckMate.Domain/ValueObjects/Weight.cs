namespace TruckMate.Domain.ValueObjects;

public sealed class Weight : IEquatable<Weight>
{
    public decimal Value { get; }

    public Weight(decimal value)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Weight cannot be negative.");

        Value = decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    }

    public static Weight Zero => new(0m);

    public bool IsZero => Value == 0m;

    public static Weight AbsoluteDifference(Weight first, Weight second)
    {
        var diff = Math.Abs(first.Value - second.Value);
        return new Weight(diff);
    }

    public bool Equals(Weight? other)
    {
        return other is not null && Value == other.Value;
    }

    public override bool Equals(object? obj)
    {
        return obj is Weight other && Equals(other);
    }

    public override int GetHashCode()
    {
        return Value.GetHashCode();
    }

    public override string ToString()
    {
        return $"{Value:0.##}";
    }
}