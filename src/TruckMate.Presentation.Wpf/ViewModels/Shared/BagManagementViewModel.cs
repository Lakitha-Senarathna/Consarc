using TruckMate.Application.Common;
using System.Collections.ObjectModel;
using System.Globalization;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Bags;
using TruckMate.Application.Features.Bags.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Shared;

public class BagManagementViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly IBagManagementService _bagService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;
    private bool _isBusy;
    private bool _includeInactive = true;
    private bool _isEditorOpen;
    private bool _isEditing;
    private int? _editingId;
    private string _searchText = string.Empty;
    private string _code = string.Empty;
    private string _name = string.Empty;
    private string _unitWeightGramsText = string.Empty;
    private string _statusMessage = "Ready";
    private string _errorMessage = string.Empty;
    private string _activeBagSummary = "No active bag";
    private BagListItemViewModel? _selectedBag;
    private byte[] _editingRowVersion = Array.Empty<byte>();

    protected BagManagementViewModel(
        IBagManagementService bagService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger,
        bool showAuditColumns)
    {
        _bagService = bagService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;
        ShowAuditColumns = showAuditColumns;

        LoadCommand = new AsyncRelayCommand(LoadAsync, CanRunCommands);
        SearchCommand = new AsyncRelayCommand(LoadAsync, CanRunCommands);
        ClearSearchCommand = new RelayCommand(ClearSearch, () => !IsBusy);
        NewCommand = new RelayCommand(NewBag, () => !IsBusy);
        EditCommand = new RelayCommand<BagListItemViewModel>(EditBag, x => x is not null && !IsBusy);
        SaveCommand = new AsyncRelayCommand(SaveAsync, CanSave);
        CancelEditCommand = new RelayCommand(CancelEdit, () => !IsBusy && IsEditorOpen);
        ActivateCommand = new RelayCommand<BagListItemViewModel>(bag => _ = ActivateAsync(bag, DisposalToken), x => x is not null && !x.IsActive && !IsBusy);
        DeactivateCommand = new RelayCommand<BagListItemViewModel>(bag => _ = DeactivateAsync(bag, DisposalToken), x => x is not null && x.IsActive && !IsBusy);
        DeleteCommand = new RelayCommand<BagListItemViewModel>(bag => _ = DeleteAsync(bag, DisposalToken), x => x is not null && !x.IsActive && !x.IsUsedInTransactions && !IsBusy);
    }

    public ObservableCollection<BagListItemViewModel> Bags { get; } = new();

    public bool ShowAuditColumns { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                RaiseCommandStates();
        }
    }

    public bool IncludeInactive
    {
        get => _includeInactive;
        set => SetProperty(ref _includeInactive, value);
    }

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public BagListItemViewModel? SelectedBag
    {
        get => _selectedBag;
        set
        {
            if (SetProperty(ref _selectedBag, value))
                RaiseCommandStates();
        }
    }

    public bool IsEditorOpen
    {
        get => _isEditorOpen;
        private set
        {
            if (SetProperty(ref _isEditorOpen, value))
                RaiseCommandStates();
        }
    }

    public bool IsEditing
    {
        get => _isEditing;
        private set
        {
            if (SetProperty(ref _isEditing, value))
            {
                OnPropertyChanged(nameof(EditorTitle));
                OnPropertyChanged(nameof(CanEditCodeAndWeight));
            }
        }
    }

    public string EditorTitle => IsEditing ? "Edit Bag" : "New Bag";

    public bool CanEditCodeAndWeight => !IsEditing || SelectedBag?.IsActive != true;

    public string Code
    {
        get => _code;
        set
        {
            if (SetProperty(ref _code, value))
                RaiseCommandStates();
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
                RaiseCommandStates();
        }
    }

    public string UnitWeightGramsText
    {
        get => _unitWeightGramsText;
        set
        {
            if (SetProperty(ref _unitWeightGramsText, value))
                RaiseCommandStates();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public string ActiveBagSummary
    {
        get => _activeBagSummary;
        private set => SetProperty(ref _activeBagSummary, value);
    }

    public AsyncRelayCommand LoadCommand { get; }
    public AsyncRelayCommand SearchCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand NewCommand { get; }
    public RelayCommand<BagListItemViewModel> EditCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public RelayCommand CancelEditCommand { get; }
    public RelayCommand<BagListItemViewModel> ActivateCommand { get; }
    public RelayCommand<BagListItemViewModel> DeactivateCommand { get; }
    public RelayCommand<BagListItemViewModel> DeleteCommand { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (Bags.Count == 0)
            await LoadAsync(cancellationToken);
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            StatusMessage = "Loading bags...";

            var result = await _bagService.SearchAsync(SearchText, IncludeInactive, cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                ErrorMessage = result.Error ?? "Bags could not be loaded.";
                StatusMessage = "Load failed";
                return;
            }

            Bags.Clear();
            foreach (var bag in result.Value)
                Bags.Add(new BagListItemViewModel(bag));

            SelectedBag = Bags.FirstOrDefault(x => x.Id == SelectedBag?.Id) ?? Bags.FirstOrDefault();
            await RefreshActiveBagSummaryAsync(cancellationToken);
            StatusMessage = $"{Bags.Count} bag(s) loaded";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ErrorMessage = "Bags could not be loaded. The error was logged.";
            StatusMessage = "Load failed";
            await LogUiFailureAsync(ex, nameof(LoadAsync));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearSearch()
    {
        SearchText = string.Empty;
        IncludeInactive = true;
        _ = LoadAsync(DisposalToken);
    }

    private void NewBag()
    {
        if (IsBusy)
            return;

        _editingId = null;
        _editingRowVersion = Array.Empty<byte>();
        Code = string.Empty;
        Name = string.Empty;
        UnitWeightGramsText = string.Empty;
        IsEditing = false;
        ErrorMessage = string.Empty;
        IsEditorOpen = true;
    }

    private void EditBag(BagListItemViewModel? bag)
    {
        if (bag is null || IsBusy)
            return;

        SelectedBag = bag;
        _editingId = bag.Id;
        _editingRowVersion = bag.RowVersion;
        Code = bag.Code;
        Name = bag.Name;
        UnitWeightGramsText = bag.UnitWeightGramsText;
        IsEditing = true;
        ErrorMessage = string.Empty;
        IsEditorOpen = true;
        OnPropertyChanged(nameof(CanEditCodeAndWeight));
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            StatusMessage = "Saving bag...";

            if (!TryParseUnitWeight(out var unitWeightGrams, out var validationError))
            {
                ErrorMessage = validationError;
                StatusMessage = "Validation failed";
                return;
            }

            var result = IsEditing && _editingId.HasValue
                ? await _bagService.UpdateAsync(new UpdateBagRequest
                {
                    Id = _editingId.Value,
                    Code = Code,
                    Name = Name,
                    UnitWeightGrams = unitWeightGrams,
                    RowVersion = _editingRowVersion
                }, cancellationToken)
                : await _bagService.CreateAsync(new CreateBagRequest
                {
                    Code = Code,
                    Name = Name,
                    UnitWeightGrams = unitWeightGrams,
                    ActivateAfterCreate = Bags.All(x => !x.IsActive)
                }, cancellationToken);

            if (!result.IsSuccess)
            {
                ErrorMessage = result.Error ?? "Bag could not be saved.";
                StatusMessage = "Save failed";
                return;
            }

            IsEditorOpen = false;
            StatusMessage = "Bag saved";
            IsBusy = false;
            await LoadAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ErrorMessage = "Bag could not be saved. The error was logged.";
            StatusMessage = "Save failed";
            await LogUiFailureAsync(ex, nameof(SaveAsync));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void CancelEdit()
    {
        IsEditorOpen = false;
        ErrorMessage = string.Empty;
    }

    private async Task ActivateAsync(BagListItemViewModel? bag, CancellationToken cancellationToken)
    {
        if (bag is null || IsBusy)
            return;

        if (!_dialogService.Confirm($"Activate Bag Type {bag.Code}?", "Activate Bag"))
            return;

        await RunBagActionAsync(
            () => _bagService.ActivateAsync(bag.Id, bag.RowVersion, cancellationToken),
            "Bag activated",
            "Activation failed",
            cancellationToken);
    }

    private async Task DeactivateAsync(BagListItemViewModel? bag, CancellationToken cancellationToken)
    {
        if (bag is null || IsBusy)
            return;

        if (!_dialogService.Confirm($"Deactivate active bag {bag.Code}?", "Deactivate Bag"))
            return;

        await RunBagActionAsync(
            () => _bagService.DeactivateAsync(bag.Id, bag.RowVersion, cancellationToken),
            "Bag deactivated",
            "Deactivation failed",
            cancellationToken);
    }

    private async Task DeleteAsync(BagListItemViewModel? bag, CancellationToken cancellationToken)
    {
        if (bag is null || IsBusy)
            return;

        if (!_dialogService.Confirm($"Delete unused inactive bag {bag.Code}?", "Delete Bag"))
            return;

        await RunBagActionAsync(
            () => _bagService.DeleteUnusedInactiveAsync(bag.Id, bag.RowVersion, cancellationToken),
            "Bag deleted",
            "Delete failed",
            cancellationToken);
    }

    private async Task RunBagActionAsync(
        Func<Task<global::TruckMate.Application.Common.Result>> action,
        string successMessage,
        string failureStatus,
        CancellationToken cancellationToken)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            StatusMessage = "Working...";

            var result = await action();
            if (!result.IsSuccess)
            {
                ErrorMessage = result.Error ?? failureStatus;
                StatusMessage = failureStatus;
                return;
            }

            StatusMessage = successMessage;
            IsBusy = false;
            await LoadAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"{failureStatus}. The error was logged.";
            StatusMessage = failureStatus;
            await LogUiFailureAsync(ex, nameof(RunBagActionAsync));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task RefreshActiveBagSummaryAsync(CancellationToken cancellationToken)
    {
        var activeCount = Bags.Count(x => x.IsActive);
        ActiveBagSummary = activeCount == 0
            ? "No active Bag Types in this view"
            : $"{activeCount} active Bag Type(s) in this view";
        return Task.CompletedTask;
    }

    private bool TryParseUnitWeight(out decimal unitWeightGrams, out string error)
    {
        unitWeightGrams = 0m;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(Code))
        {
            error = "Bag code is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            error = "Bag name is required.";
            return false;
        }

        if (!InputDecimalParser.TryParse(UnitWeightGramsText, out unitWeightGrams, out var parseError))
        {
            error = $"Bag unit weight must be a valid decimal gram value. {parseError}";
            return false;
        }

        if (unitWeightGrams <= 0)
        {
            error = "Bag unit weight must be greater than zero.";
            return false;
        }

        if (decimal.Round(unitWeightGrams, 3) != unitWeightGrams)
        {
            error = "Bag unit weight can have at most 3 decimal places.";
            return false;
        }

        return true;
    }

    private bool CanSave()
    {
        return !IsBusy &&
            IsEditorOpen &&
            !string.IsNullOrWhiteSpace(Code) &&
            !string.IsNullOrWhiteSpace(Name) &&
            !string.IsNullOrWhiteSpace(UnitWeightGramsText);
    }

    private bool CanRunCommands()
    {
        return !IsBusy;
    }

    private void RaiseCommandStates()
    {
        LoadCommand.RaiseCanExecuteChanged();
        SearchCommand.RaiseCanExecuteChanged();
        ClearSearchCommand.RaiseCanExecuteChanged();
        NewCommand.RaiseCanExecuteChanged();
        EditCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        CancelEditCommand.RaiseCanExecuteChanged();
        ActivateCommand.RaiseCanExecuteChanged();
        DeactivateCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanEditCodeAndWeight));
    }

    private async Task LogUiFailureAsync(Exception exception, string methodName)
    {
        await LogSafelyAsync(
            _exceptionLogger,
            exception,
            "Bag management UI action failed",
            methodName,
            new ExceptionLogContext { MethodName = methodName });
    }
}
