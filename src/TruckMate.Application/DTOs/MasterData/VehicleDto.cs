namespace TruckMate.Application.DTOs.MasterData;

public sealed class VehicleDto
{
    public string RegistrationNumber { get; init; } = string.Empty;
    public int? TransporterId { get; init; }
    public decimal? DefaultTareWeight { get; init; }
    public decimal MinAllowedWeight { get; init; }
    public decimal MaxAllowedWeight { get; init; }
    public bool IsActive { get; init; }
}