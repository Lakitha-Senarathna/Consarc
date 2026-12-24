namespace TruckMate.Application.DTOs.MasterData;

public sealed class MaterialDto
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string MaterialType { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public bool IsErpManaged { get; init; }
    public bool IsActive { get; init; }
}
