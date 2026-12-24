namespace TruckMate.Application.DTOs.Bags;

public sealed class UpdateBagRequest
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public decimal UnitWeightGrams { get; init; }
    public byte[] RowVersion { get; init; } = Array.Empty<byte>();
}
