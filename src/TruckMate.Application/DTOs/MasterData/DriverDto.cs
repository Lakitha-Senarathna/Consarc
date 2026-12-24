namespace TruckMate.Application.DTOs.MasterData;

public sealed class DriverDto
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? ContactNumber { get; init; }
    public bool IsActive { get; init; }
}