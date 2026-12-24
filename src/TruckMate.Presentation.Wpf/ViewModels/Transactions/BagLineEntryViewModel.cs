using TruckMate.Application.DTOs.Transactions;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

public sealed class BagLineEntryViewModel : ViewModelBase
{
    private ActiveBagOptionDto? _selectedBag;
    private string _countText = string.Empty;

    public BagLineEntryViewModel() { }

    public BagLineEntryViewModel(int legacyCount)
    {
        if (legacyCount <= 0) throw new ArgumentOutOfRangeException(nameof(legacyCount));
        IsCountLocked = true;
        CountText = legacyCount.ToString();
    }

    public BagLineEntryViewModel(TransactionBagLineDto snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        IsLocked = true;
        IsCountLocked = true;
        BagId = snapshot.BagId;
        BagLabel = $"{snapshot.BagCode} - {snapshot.BagName}";
        UnitWeightGrams = snapshot.UnitWeightGrams;
        CountText = snapshot.Count.ToString();
        SnapshotDeductionKilograms = snapshot.DeductionKilograms;
    }

    public bool IsLocked { get; }
    public bool IsCountLocked { get; }
    public int BagId { get; }
    public string BagLabel { get; } = string.Empty;
    public decimal UnitWeightGrams { get; }
    public decimal SnapshotDeductionKilograms { get; }

    public ActiveBagOptionDto? SelectedBag
    {
        get => _selectedBag;
        set
        {
            if (SetProperty(ref _selectedBag, value))
            {
                OnPropertyChanged(nameof(DeductionKilograms));
                OnPropertyChanged(nameof(UnitWeightText));
            }
        }
    }

    public string CountText
    {
        get => _countText;
        set
        {
            if (SetProperty(ref _countText, value))
                OnPropertyChanged(nameof(DeductionKilograms));
        }
    }

    public decimal DeductionKilograms => IsLocked
        ? SnapshotDeductionKilograms
        : SelectedBag is not null && int.TryParse(CountText, out var count) && count > 0
            ? count * SelectedBag.UnitWeightGrams / 1000m
            : 0m;

    public string UnitWeightText => IsLocked
        ? $"{UnitWeightGrams:N3} g"
        : SelectedBag is null ? string.Empty : $"{SelectedBag.UnitWeightGrams:N3} g";

    public bool TryGetInput(out BagLineInputDto? input)
    {
        input = null;
        if (IsLocked || SelectedBag is null || !int.TryParse(CountText, out var count) || count <= 0)
            return false;
        input = new BagLineInputDto(SelectedBag.Id, count);
        return true;
    }
}
