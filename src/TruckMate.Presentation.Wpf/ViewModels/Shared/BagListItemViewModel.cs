using TruckMate.Application.DTOs.Bags;

namespace TruckMate.Presentation.Wpf.ViewModels.Shared;

public sealed class BagListItemViewModel
{
    public BagListItemViewModel(BagListItemDto dto)
    {
        Id = dto.Id;
        Code = dto.Code;
        Name = dto.Name;
        UnitWeightGrams = dto.UnitWeightGrams;
        IsActive = dto.IsActive;
        IsUsedInTransactions = dto.IsUsedInTransactions;
        CreatedAtUtc = dto.CreatedAtUtc;
        CreatedBy = dto.CreatedBy;
        LastModifiedAtUtc = dto.LastModifiedAtUtc;
        LastModifiedBy = dto.LastModifiedBy;
        RowVersion = dto.RowVersion;
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public decimal UnitWeightGrams { get; }
    public bool IsActive { get; }
    public bool IsUsedInTransactions { get; }
    public DateTime CreatedAtUtc { get; }
    public string? CreatedBy { get; }
    public DateTime? LastModifiedAtUtc { get; }
    public string? LastModifiedBy { get; }
    public byte[] RowVersion { get; }

    public string StatusText => IsActive ? "Active" : "Inactive";
    public string UsedText => IsUsedInTransactions ? "Used" : "Unused";
    public string UnitWeightGramsText => UnitWeightGrams.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    public string UnitWeightKilogramsText => (UnitWeightGrams / 1000m).ToString("0.###");
}
