namespace TruckMate.Application.DTOs.MasterData;

public sealed class SupplierDto
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Address { get; init; }
    public string? Contact { get; init; }
    public string Source { get; init; } = string.Empty;
    public bool IsErpManaged { get; init; }
    public bool IsActive { get; init; }
}
