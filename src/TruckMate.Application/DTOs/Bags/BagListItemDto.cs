namespace TruckMate.Application.DTOs.Bags;

public sealed class BagListItemDto
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public decimal UnitWeightGrams { get; init; }
    public bool IsActive { get; init; }
    public bool IsUsedInTransactions { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public string? CreatedBy { get; init; }
    public DateTime? LastModifiedAtUtc { get; init; }
    public string? LastModifiedBy { get; init; }
    public byte[] RowVersion { get; init; } = Array.Empty<byte>();

    public decimal UnitWeightKilograms => UnitWeightGrams / 1000m;
}
