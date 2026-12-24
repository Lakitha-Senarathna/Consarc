namespace TruckMate.Application.DTOs.Bags;

public sealed class CreateBagRequest
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public decimal UnitWeightGrams { get; init; }
    public bool ActivateAfterCreate { get; init; }
}
