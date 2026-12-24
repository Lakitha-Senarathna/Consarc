namespace TruckMate.Application.DTOs.MasterData;

public sealed class TransporterDto
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool IsActive { get; init; }
}