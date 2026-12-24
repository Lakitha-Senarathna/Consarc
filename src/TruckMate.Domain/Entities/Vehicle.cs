using TruckMate.Domain.Common;
using TruckMate.Domain.ValueObjects;

namespace TruckMate.Domain.Entities;

public sealed class Vehicle : AuditableEntity<string>
{
    public string RegistrationNumber { get; private set; } = string.Empty;
    public int? TransporterId { get; private set; }
    public decimal? DefaultTareWeight { get; private set; }
    public decimal MinAllowedWeight { get; private set; }
    public decimal MaxAllowedWeight { get; private set; }
    public bool IsActive { get; private set; }

    private Vehicle() { }

    public Vehicle(
        string registrationNumber,
        int? transporterId,
        decimal? defaultTareWeight,
        decimal minAllowedWeight,
        decimal maxAllowedWeight)
    {
        RegistrationNumber = VehicleNumber.Normalize(registrationNumber);
        Id = RegistrationNumber;

        if (transporterId.HasValue && transporterId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(transporterId));

        if (defaultTareWeight.HasValue && defaultTareWeight.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(defaultTareWeight), "Default tare weight cannot be negative.");

        if (minAllowedWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(minAllowedWeight), "Min allowed weight cannot be negative.");

        if (maxAllowedWeight <= minAllowedWeight)
            throw new ArgumentException("Max allowed weight must be greater than min allowed weight.");

        TransporterId = transporterId;
        DefaultTareWeight = defaultTareWeight;
        MinAllowedWeight = decimal.Round(minAllowedWeight, 2, MidpointRounding.AwayFromZero);
        MaxAllowedWeight = decimal.Round(maxAllowedWeight, 2, MidpointRounding.AwayFromZero);
        IsActive = true;
    }

    public void Update(
        int? transporterId,
        decimal? defaultTareWeight,
        decimal minAllowedWeight,
        decimal maxAllowedWeight)
    {
        if (transporterId.HasValue && transporterId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(transporterId));

        if (defaultTareWeight.HasValue && defaultTareWeight.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(defaultTareWeight));

        if (minAllowedWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(minAllowedWeight));

        if (maxAllowedWeight <= minAllowedWeight)
            throw new ArgumentException("Max allowed weight must be greater than min allowed weight.");

        TransporterId = transporterId;
        DefaultTareWeight = defaultTareWeight;
        MinAllowedWeight = decimal.Round(minAllowedWeight, 2, MidpointRounding.AwayFromZero);
        MaxAllowedWeight = decimal.Round(maxAllowedWeight, 2, MidpointRounding.AwayFromZero);
    }

    public bool IsWeightWithinRange(decimal weight)
    {
        return weight >= MinAllowedWeight && weight <= MaxAllowedWeight;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;
}