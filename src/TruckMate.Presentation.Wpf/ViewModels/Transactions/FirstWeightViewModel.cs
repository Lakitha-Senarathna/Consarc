using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

public sealed partial class FirstWeightViewModel : ViewModelBase, IDisposable
{
    private readonly TransactionApplicationService _transactionService;
    private readonly SystemSettingsManagementService _settingsService;
    private readonly IIndicatorStateStore _indicatorStateStore;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly IMasterDataLookupCache _masterDataCache;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly EventHandler<IndicatorReading> _readingChangedHandler;

    private string _transactionNumber = string.Empty;
    private DirectionType _direction = DirectionType.GR;
    private string _vehicleNumber = string.Empty;
    private string _jobFinancialYear = DimoJobNumberHelper.DefaultFinancialYear;
    private string _jobRunningNumber = string.Empty;

    private PartyLookupItem? _selectedSupplier;
    private PartyLookupItem? _selectedMaterial;
    private PartyLookupItem? _selectedTransporter;

    private string _supplierText = string.Empty;
    private string _materialText = string.Empty;
    private string _transporterText = string.Empty;

    private string _driverName = string.Empty;
    private string _purchaseOrderNumber = string.Empty;
    private string _remark = string.Empty;
    private decimal _liveWeight;
    private string _statusMessage = string.Empty;
    private bool _isCameraSectionVisible = true;
    private bool _isBusy;
    private bool _isLookupLoaded;

    private string _currentWeight = "0";
    private bool _isWeightStable;
    private string _indicatorHealthStatus = TruckMate.Domain.Enums.IndicatorHealthStatus.Offline.ToString();
    private TicketPrintMode _printMode = TicketPrintMode.Split;
    // Consarc prints on demand (Manual Print / Reprint), never automatically after a weight.
    private bool _autoPrintFirstWeight = false;

    private bool _isSupplierDropDownOpen;
    private bool _isMaterialDropDownOpen;
    private bool _isTransporterDropDownOpen;
    private bool _isUpdatingTransporterLookup;
    private bool _isProgrammaticSupplierSelection;
    private bool _isProgrammaticMaterialSelection;
    private bool _isProgrammaticTransporterSelection;
    private bool _loggedTransporterLookupStateIssue;
    private bool _loggedTransporterFilterReentry;
    private int _transporterFilterDepth;
    private CancellationTokenSource? _supplierSearchCts;
    private CancellationTokenSource? _materialSearchCts;

    private DirectionOptionDto? _selectedDirectionOption;

    public FirstWeightViewModel(
        TransactionApplicationService transactionService,
        SystemSettingsManagementService settingsService,
        IIndicatorStateStore indicatorStateStore,
        IExceptionLogger exceptionLogger,
        IMasterDataLookupCache masterDataCache,
        GatePassLookupService gatePassLookup,
        GatePassSettingsService gatePassSettings)
    {
        _gatePassLookup = gatePassLookup ?? throw new ArgumentNullException(nameof(gatePassLookup));
        _gatePassSettings = gatePassSettings ?? throw new ArgumentNullException(nameof(gatePassSettings));
        LookupGatePassCommand = new AsyncRelayCommand(LookupGatePassAsync, CanLookupGatePass);
        ChooseGatePassCommand = new AsyncRelayCommand(ChooseGatePassAsync, CanChooseGatePass);

        _transactionService = transactionService ?? throw new ArgumentNullException(nameof(transactionService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _indicatorStateStore = indicatorStateStore ?? throw new ArgumentNullException(nameof(indicatorStateStore));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));
        _masterDataCache = masterDataCache ?? throw new ArgumentNullException(nameof(masterDataCache));

        SaveCommand = new AsyncRelayCommand(SaveAsync, CanSave);
        AddBagLineCommand = new RelayCommand(AddBagLine);
        RemoveBagLineCommand = new RelayCommand<BagLineEntryViewModel>(RemoveBagLine);

        var current = _indicatorStateStore.CurrentReading;
        CurrentWeight = current.DisplayWeight;
        LiveWeight = current.Weight;
        IsWeightStable = IsUsableStableReading(current);
        IndicatorHealthStatus = current.HealthStatus.ToString();

        _readingChangedHandler = (_, reading) =>
        {
            if (IsDisposed)
                return;

            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsDisposed)
                    return;

                CurrentWeight = reading.DisplayWeight;
                LiveWeight = reading.Weight;
                IsWeightStable = IsUsableStableReading(reading);
                IndicatorHealthStatus = reading.HealthStatus.ToString();
            }));
        };

        _indicatorStateStore.ReadingChanged += _readingChangedHandler;

        _ = LoadDirectionOptionsAsync();
    }

    public ObservableCollection<DirectionOptionDto> AllDirectionOptions { get; } = new();
    public ObservableCollection<DirectionOptionDto> FilteredDirectionOptions { get; } = new();

    public ObservableCollection<PartyLookupItem> AllSuppliers { get; } = new();
    public ObservableCollection<PartyLookupItem> AllMaterials { get; } = new();
    public ObservableCollection<PartyLookupItem> AllTransporters { get; } = new();

    public ObservableCollection<PartyLookupItem> Suppliers => AllSuppliers;
    public ObservableCollection<PartyLookupItem> Materials => AllMaterials;
    public ObservableCollection<PartyLookupItem> Transporters => AllTransporters;

    public ObservableCollection<PartyLookupItem> FilteredSuppliers { get; } = new();
    public ObservableCollection<PartyLookupItem> FilteredMaterials { get; } = new();
    public ObservableCollection<PartyLookupItem> FilteredTransporters { get; } = new();

    public ObservableCollection<CameraFeedItem> CameraFeeds { get; } = new();

    public ObservableCollection<ActiveBagOptionDto> ActiveBagOptions { get; } = new();
    public ObservableCollection<BagLineEntryViewModel> BagLines { get; } = new();
    public RelayCommand AddBagLineCommand { get; }
    public RelayCommand<BagLineEntryViewModel> RemoveBagLineCommand { get; }

    public ICommand SaveCommand { get; }

    public async Task InitializeForVehicleAsync(
        string vehicleNumber,
        TicketPrintMode printMode,
        CancellationToken cancellationToken = default)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
        var token = linkedCts.Token;

        await _initializeLock.WaitAsync(token);

        try
        {
            VehicleNumber = vehicleNumber?.Trim().ToUpperInvariant() ?? string.Empty;
            _printMode = printMode;

            StatusMessage = string.Empty;
            DriverName = string.Empty;
            PurchaseOrderNumber = string.Empty;
            BagLines.Clear();
            Remark = string.Empty;
            JobFinancialYear = DimoJobNumberHelper.DefaultFinancialYear;
            JobRunningNumber = string.Empty;

            SelectedSupplier = null;
            SelectedMaterial = null;
            SelectedTransporter = null;

            SupplierText = string.Empty;
            MaterialText = string.Empty;
            TransporterText = string.Empty;

            TransactionNumber = await _transactionService.GenerateTransactionNumberAsync(token);
            var activeBags = await _transactionService.GetActiveBagOptionsAsync(token);
            ActiveBagOptions.Clear();
            if (activeBags.IsSuccess && activeBags.Value is not null)
            {
                foreach (var bag in activeBags.Value)
                    ActiveBagOptions.Add(bag);
            }

            IsGr = true;

            if (!_isLookupLoaded)
            {
                await LoadLookupsAsync(token);
                await LoadCameraFeedsAsync(token);
                _isLookupLoaded = true;
            }

            ApplyAllLookupFilters();

            // ERP Gate Pass: reset any earlier verification and, when the integration is on, start the single automatic
            // lookup (it runs in the background; the window opens at once).
            await PrepareGatePassForVehicleAsync(token);
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    public string TransactionNumber
    {
        get => _transactionNumber;
        set => SetProperty(ref _transactionNumber, value);
    }

    // Mode radio buttons: IN (GR) / OUT (GD) / Internal Transfer (IT). Exactly one is true; an unchecked radio writes false and is ignored.
    public bool IsGr
    {
        get => _direction == DirectionType.GR;
        set { if (value) SetDirection(DirectionType.GR); }
    }

    public bool IsGd
    {
        get => _direction == DirectionType.GD;
        set { if (value) SetDirection(DirectionType.GD); }
    }

    public bool IsInternalTransfer
    {
        get => _direction == DirectionType.IT;
        set { if (value) SetDirection(DirectionType.IT); }
    }

    private void SetDirection(DirectionType direction)
    {
        if (_direction == direction)
            return;

        _direction = direction;
        OnPropertyChanged(nameof(IsGr));
        OnPropertyChanged(nameof(IsGd));
        OnPropertyChanged(nameof(IsInternalTransfer));
        FilterDirectionOptions();
    }

    public string VehicleNumber
    {
        get => _vehicleNumber;
        set
        {
            if (SetProperty(ref _vehicleNumber, value))
                OnVehicleNumberChangedForGatePass();
        }
    }

    public bool IsSupplierDropDownOpen
    {
        get => _isSupplierDropDownOpen;
        set => SetProperty(ref _isSupplierDropDownOpen, value);
    }

    public bool IsMaterialDropDownOpen
    {
        get => _isMaterialDropDownOpen;
        set => SetProperty(ref _isMaterialDropDownOpen, value);
    }

    public bool IsTransporterDropDownOpen
    {
        get => _isTransporterDropDownOpen;
        set => SetProperty(ref _isTransporterDropDownOpen, value);
    }

    public DirectionOptionDto? SelectedDirectionOption
    {
        get => _selectedDirectionOption;
        set => SetProperty(ref _selectedDirectionOption, value);
    }

    public PartyLookupItem? SelectedSupplier
    {
        get => _selectedSupplier;
        set
        {
            if (ReferenceEquals(_selectedSupplier, value))
                return;

            _selectedSupplier = value;
            OnPropertyChanged();

            if (value is not null)
            {
                try
                {
                    _isProgrammaticSupplierSelection = true;
                    SupplierText = value.DisplayText;
                }
                finally
                {
                    _isProgrammaticSupplierSelection = false;
                }
            }
        }
    }

    public PartyLookupItem? SelectedMaterial
    {
        get => _selectedMaterial;
        set
        {
            if (ReferenceEquals(_selectedMaterial, value))
                return;

            _selectedMaterial = value;
            OnPropertyChanged();

            if (value is not null)
            {
                try
                {
                    _isProgrammaticMaterialSelection = true;
                    MaterialText = value.DisplayText;
                }
                finally
                {
                    _isProgrammaticMaterialSelection = false;
                }
            }
        }
    }

    public PartyLookupItem? SelectedTransporter
    {
        get => _selectedTransporter;
        set
        {
            if (ReferenceEquals(_selectedTransporter, value))
                return;

            _selectedTransporter = value;
            OnPropertyChanged();

            if (value is not null)
            {
                try
                {
                    _isProgrammaticTransporterSelection = true;
                    TransporterText = value.Name;
                }
                finally
                {
                    _isProgrammaticTransporterSelection = false;
                }
            }
        }
    }

    public string SupplierText
    {
        get => _supplierText;
        set
        {
            if (SetProperty(ref _supplierText, value))
            {
                if (!_isProgrammaticSupplierSelection)
                    FilterSuppliers(value);

                SelectExactSupplierMatch(value);

                IsSupplierDropDownOpen =
                    !string.IsNullOrWhiteSpace(value) &&
                    FilteredSuppliers.Count > 0;
            }
        }
    }

    public string MaterialText
    {
        get => _materialText;
        set
        {
            if (SetProperty(ref _materialText, value))
            {
                if (!_isProgrammaticMaterialSelection)
                    FilterMaterials(value);

                SelectExactMaterialMatch(value);

                IsMaterialDropDownOpen =
                    !string.IsNullOrWhiteSpace(value) &&
                    FilteredMaterials.Count > 0;
            }
        }
    }

    public string TransporterText
    {
        get => _transporterText;
        set
        {
            if (SetProperty(ref _transporterText, value))
            {
                if (!_isProgrammaticTransporterSelection)
                    FilterTransporters(value);

                SelectExactMatch(Transporters, value, ref _selectedTransporter, nameof(SelectedTransporter));

                IsTransporterDropDownOpen =
                    !string.IsNullOrWhiteSpace(value) &&
                    FilteredTransporters.Count > 0;
            }
        }
    }

    public string DriverName
    {
        get => _driverName;
        set => SetProperty(ref _driverName, value);
    }

    public string PurchaseOrderNumber
    {
        get => _purchaseOrderNumber;
        set => SetProperty(ref _purchaseOrderNumber, value);
    }

    private void AddBagLine() => BagLines.Add(new BagLineEntryViewModel());

    private void RemoveBagLine(BagLineEntryViewModel? line)
    {
        if (line is not null && !line.IsLocked)
            BagLines.Remove(line);
    }

    private bool TryGetBagLines(out IReadOnlyList<BagLineInputDto> inputs)
    {
        var result = new List<BagLineInputDto>(BagLines.Count);
        foreach (var line in BagLines)
        {
            if (!line.TryGetInput(out var input) || input is null)
            {
                inputs = Array.Empty<BagLineInputDto>();
                return false;
            }
            result.Add(input);
        }

        inputs = result;
        return result.Select(x => x.BagId).Distinct().Count() == result.Count;
    }

    public string Remark
    {
        get => _remark;
        set => SetProperty(ref _remark, value);
    }

    public string JobFinancialYear
    {
        get => _jobFinancialYear;
        set => SetProperty(ref _jobFinancialYear, value);
    }

    public string JobRunningNumber
    {
        get => _jobRunningNumber;
        set
        {
            var normalized = DimoJobNumberHelper.NormalizeRunningNumber(value);
            SetProperty(ref _jobRunningNumber, normalized);
        }
    }

    public decimal LiveWeight
    {
        get => _liveWeight;
        set => SetProperty(ref _liveWeight, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public bool IsCameraSectionVisible
    {
        get => _isCameraSectionVisible;
        set => SetProperty(ref _isCameraSectionVisible, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value) && SaveCommand is AsyncRelayCommand asyncCommand)
                asyncCommand.RaiseCanExecuteChanged();
        }
    }

    public string CurrentWeight
    {
        get => _currentWeight;
        set => SetProperty(ref _currentWeight, value);
    }

    public bool IsWeightStable
    {
        get => _isWeightStable;
        set => SetProperty(ref _isWeightStable, value);
    }

    public string IndicatorHealthStatus
    {
        get => _indicatorHealthStatus;
        set => SetProperty(ref _indicatorHealthStatus, value);
    }

    public int CameraColumns => CameraFeeds.Count <= 1 ? 1 : 2;

    public bool AutoPrintFirstWeight
    {
        get => _autoPrintFirstWeight;
        set => SetProperty(ref _autoPrintFirstWeight, value);
    }

    private readonly WeighingSaveLifecycle _saveLifecycle = new();

    /// <summary>True while the save is running; the window must refuse to close (X, Escape, Alt+F4).</summary>
    public bool IsCloseBlocked => _saveLifecycle.IsCloseBlocked;

    /// <summary>True once the first weight was saved. The window closes itself and Save stays disabled.</summary>
    public bool IsSaveCompleted => _saveLifecycle.IsCompleted;

    /// <summary>Raised after a successful save so the window can close itself.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Called by the window when the user tries to close during a save. Status text only, no dialog.</summary>
    public void NotifyCloseBlocked()
    {
        if (!string.Equals(StatusMessage, WeighingSaveLifecycle.CloseBlockedMessage, StringComparison.Ordinal))
            StatusMessage = WeighingSaveLifecycle.CloseBlockedMessage;
    }

    private bool CanSave() => !IsBusy && _saveLifecycle.CanStartSave && IsGatePassRequirementMet;

    private static bool IsUsableStableReading(IndicatorReading reading)
    {
        return reading.IsOnline &&
               reading.HealthStatus == TruckMate.Domain.Enums.IndicatorHealthStatus.Online &&
               reading.IsStable;
    }

    private void SelectExactMatch(
        ObservableCollection<PartyLookupItem> source,
        string? text,
        ref PartyLookupItem? selectedField,
        string selectedPropertyName)
    {
        if (source is null)
            return;

        var normalized = text?.Trim() ?? string.Empty;

        var matched = string.IsNullOrWhiteSpace(normalized)
            ? null
            : source.FirstOrDefault(x =>
                string.Equals(x?.Code, normalized, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x?.Name, normalized, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x?.DisplayText, normalized, StringComparison.OrdinalIgnoreCase));

        if (!ReferenceEquals(selectedField, matched))
        {
            selectedField = matched;
            OnPropertyChanged(selectedPropertyName);
        }
    }

    private void FilterSuppliers(string? searchText)
    {
        ScheduleSupplierSearch(searchText);
    }

    private void SelectExactSupplierMatch(string? text)
    {
        var matched = FindSupplierLookup(text);
        if (!SameLookup(_selectedSupplier, matched))
        {
            _selectedSupplier = matched;
            OnPropertyChanged(nameof(SelectedSupplier));
        }
    }

    private void SelectExactMaterialMatch(string? text)
    {
        var matched = FindMaterialLookup(text);
        if (!SameLookup(_selectedMaterial, matched))
        {
            _selectedMaterial = matched;
            OnPropertyChanged(nameof(SelectedMaterial));
        }
    }

    private PartyLookupItem? FindSupplierLookup(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !_isLookupLoaded)
            return null;

        var normalized = text.Trim();
        var item = _masterDataCache.GetSuppliers(includeInactive: false).FirstOrDefault(x =>
            string.Equals(x.Code, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals($"{x.Code} - {x.Name}", normalized, StringComparison.OrdinalIgnoreCase));
        return item is null ? null : new PartyLookupItem { Id = item.Id, Code = item.Code, Name = item.Name };
    }

    private PartyLookupItem? FindMaterialLookup(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !_isLookupLoaded)
            return null;

        var normalized = text.Trim();
        var item = _masterDataCache.GetMaterials(includeInactive: false).FirstOrDefault(x =>
            string.Equals(x.Code, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals($"{x.Code} - {x.Name}", normalized, StringComparison.OrdinalIgnoreCase));
        return item is null ? null : new PartyLookupItem { Id = item.Id, Code = item.Code, Name = item.Name };
    }

    private static bool SameLookup(PartyLookupItem? left, PartyLookupItem? right) =>
        left?.Id == right?.Id &&
        string.Equals(left?.Code, right?.Code, StringComparison.Ordinal) &&
        string.Equals(left?.Name, right?.Name, StringComparison.Ordinal);

    private void FilterMaterials(string? searchText)
    {
        ScheduleMaterialSearch(searchText);
    }

    private void ScheduleSupplierSearch(string? searchText)
    {
        _supplierSearchCts?.Cancel();
        _supplierSearchCts?.Dispose();

        if (string.IsNullOrWhiteSpace(searchText))
        {
            FilteredSuppliers.Clear();
            IsSupplierDropDownOpen = false;
            _supplierSearchCts = null;
            return;
        }

        _supplierSearchCts = CancellationTokenSource.CreateLinkedTokenSource(DisposalToken);
        _ = DebounceSupplierSearchAsync(searchText.Trim(), _supplierSearchCts.Token);
    }

    private void ScheduleMaterialSearch(string? searchText)
    {
        _materialSearchCts?.Cancel();
        _materialSearchCts?.Dispose();

        if (string.IsNullOrWhiteSpace(searchText))
        {
            FilteredMaterials.Clear();
            IsMaterialDropDownOpen = false;
            _materialSearchCts = null;
            return;
        }

        _materialSearchCts = CancellationTokenSource.CreateLinkedTokenSource(DisposalToken);
        _ = DebounceMaterialSearchAsync(searchText.Trim(), _materialSearchCts.Token);
    }

    private async Task DebounceSupplierSearchAsync(string searchText, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(200, cancellationToken);
            var items = _masterDataCache.SearchSuppliers(searchText, 20)
                .Select(x => new PartyLookupItem { Id = x.Id, Code = x.Code, Name = x.Name })
                .ToArray();

            cancellationToken.ThrowIfCancellationRequested();
            ReplaceLookupSuggestions(FilteredSuppliers, items);
            IsSupplierDropDownOpen = items.Length > 0;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Supplier lookup search failed", nameof(DebounceSupplierSearchAsync));
        }
    }

    private async Task DebounceMaterialSearchAsync(string searchText, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(200, cancellationToken);
            var items = _masterDataCache.SearchMaterials(searchText, 20)
                .Select(x => new PartyLookupItem { Id = x.Id, Code = x.Code, Name = x.Name })
                .ToArray();

            cancellationToken.ThrowIfCancellationRequested();
            ReplaceLookupSuggestions(FilteredMaterials, items);
            IsMaterialDropDownOpen = items.Length > 0;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Material lookup search failed", nameof(DebounceMaterialSearchAsync));
        }
    }

    private static void ReplaceLookupSuggestions(
        ObservableCollection<PartyLookupItem> target,
        IReadOnlyList<PartyLookupItem> items)
    {
        if (SameLookupSequence(target, items))
            return;

        target.Clear();
        foreach (var item in items)
            target.Add(item);
    }

    private void FilterTransporters(string? searchText)
    {
        if (!TryEnterLookupFilter(
                ref _transporterFilterDepth,
                ref _loggedTransporterFilterReentry,
                nameof(FilterTransporters)))
        {
            return;
        }

        try
        {
            ApplyLookupFilter(
                AllTransporters,
                FilteredTransporters,
                searchText,
                ref _isUpdatingTransporterLookup,
                ref _loggedTransporterLookupStateIssue,
                nameof(FilterTransporters));
        }
        finally
        {
            _transporterFilterDepth--;
        }
    }

    private bool TryEnterLookupFilter(
        ref int depth,
        ref bool loggedReentry,
        string sourceName)
    {
        depth++;

        if (depth <= 1)
            return true;

        LogLookupStateIssueOnce(
            ref loggedReentry,
            sourceName,
            $"Recursive lookup filtering was blocked at depth {depth}.");

        depth--;
        return false;
    }

    private void ApplyLookupFilter(
        IReadOnlyCollection<PartyLookupItem>? source,
        ObservableCollection<PartyLookupItem>? target,
        string? searchText,
        ref bool isUpdating,
        ref bool loggedStateIssue,
        string sourceName)
    {
        if (isUpdating)
            return;

        if (source is null || target is null)
        {
            LogLookupStateIssueOnce(
                ref loggedStateIssue,
                sourceName,
                "Lookup filter source or target collection is not initialized.");
            return;
        }

        if (ReferenceEquals(source, target))
        {
            LogLookupStateIssueOnce(
                ref loggedStateIssue,
                sourceName,
                "Lookup filter source and target collections cannot be the same instance.");
            return;
        }

        try
        {
            isUpdating = true;

            var normalized = searchText?.Trim();

            var validItems = source
                .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.Name))
                .ToList();
            var filtered = (string.IsNullOrWhiteSpace(normalized)
                    ? validItems.OrderBy(x => x.Name)
                    : validItems
                        .Where(x => x.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(x => x.Name))
                .ToList();

            if (SameLookupSequence(target, filtered))
                return;

            target.Clear();

            foreach (var item in filtered)
            {
                if (item is not null)
                    target.Add(item);
            }
        }
        catch (Exception ex)
        {
            _ = LogExceptionAsync(
                ex,
                "First weight lookup filter failed",
                sourceName,
                new ExceptionLogContext { MethodName = sourceName });
        }
        finally
        {
            isUpdating = false;
        }
    }

    private void LogLookupStateIssueOnce(
        ref bool alreadyLogged,
        string sourceName,
        string message)
    {
        if (alreadyLogged)
            return;

        alreadyLogged = true;
        _ = LogExceptionAsync(
            new InvalidOperationException(message),
            "First weight lookup filter failed",
            sourceName,
            new ExceptionLogContext { MethodName = sourceName });
    }

    private static bool SameLookupSequence(
        ObservableCollection<PartyLookupItem> current,
        IReadOnlyList<PartyLookupItem> next)
    {
        if (current.Count != next.Count)
            return false;

        for (var i = 0; i < current.Count; i++)
        {
            var currentItem = current[i];
            var nextItem = next[i];

            if (currentItem.Id != nextItem.Id ||
                !string.Equals(currentItem.Code, nextItem.Code, StringComparison.Ordinal) ||
                !string.Equals(currentItem.Name, nextItem.Name, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static string? NormalizeLookupText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static void EnsureFilteredLookupContains(
        ObservableCollection<PartyLookupItem>? filtered,
        PartyLookupItem item,
        string? currentSearchText)
    {
        if (filtered is null || item.Id <= 0 || string.IsNullOrWhiteSpace(item.Name))
            return;

        if (!LookupMatchesSearch(item, currentSearchText))
            return;

        var existing = filtered.FirstOrDefault(x =>
            x.Id == item.Id ||
            string.Equals(x?.Name, item.Name, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            filtered.Insert(0, item);
            return;
        }

        existing.Id = item.Id;
        existing.Code = item.Code;
        existing.Name = item.Name;
    }

    private static bool LookupMatchesSearch(PartyLookupItem item, string? searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText))
            return true;

        var normalized = searchText.Trim();
        return item.Code.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
               item.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
               item.DisplayText.Contains(normalized, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyAllLookupFilters()
    {
        FilterSuppliers(SupplierText);
        FilterMaterials(MaterialText);
        FilterTransporters(TransporterText);
    }

    private async Task LoadDirectionOptionsAsync()
    {
        try
        {
            var list = await _transactionService.GetDirectionOptionsAsync(CancellationToken.None);

            AllDirectionOptions.Clear();

            foreach (var item in list)
                AllDirectionOptions.Add(item);

            FilterDirectionOptions();
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Direction options load failed", nameof(LoadDirectionOptionsAsync));
            StatusMessage = "Failed to load IN/OUT type options.";
        }
    }

    private void FilterDirectionOptions()
    {
        FilteredDirectionOptions.Clear();

        var currentDirection = _direction;

        var filtered = AllDirectionOptions
            .Where(x => x.DirectionType == currentDirection)
            .OrderBy(x => x.Id)
            .ToList();

        foreach (var option in filtered)
            FilteredDirectionOptions.Add(option);

        SelectedDirectionOption = FilteredDirectionOptions.FirstOrDefault();
    }

    //private async Task LoadLookupsAsync(CancellationToken cancellationToken)
    //{
    //    try
    //    {
    //        cancellationToken.ThrowIfCancellationRequested();

    //        Suppliers.Clear();
    //        Materials.Clear();
    //        Transporters.Clear();

    //        FilteredSuppliers.Clear();
    //        FilteredMaterials.Clear();
    //        FilteredTransporters.Clear();

    //        var suppliersTask = _transactionService.GetActiveSuppliersAsync(cancellationToken);
    //        var materialsTask = _transactionService.GetActiveMaterialsAsync(cancellationToken);
    //        var transportersTask = _transactionService.GetActiveTransportersAsync(cancellationToken);

    //        await Task.WhenAll(suppliersTask, materialsTask, transportersTask);

    //        foreach (var item in suppliersTask.Result.OrderBy(x => x.Name))
    //            Suppliers.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });

    //        foreach (var item in materialsTask.Result.OrderBy(x => x.Name))
    //            Materials.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });

    //        foreach (var item in transportersTask.Result.OrderBy(x => x.Name))
    //            Transporters.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });

    //        ApplyAllLookupFilters();
    //    }
    //    catch (OperationCanceledException)
    //    {
    //    }
    //    catch (Exception ex)
    //    {
    //        await LogExceptionAsync(ex, "First weight lookup load failed", nameof(LoadLookupsAsync));
    //        StatusMessage = $"Failed to load lookup data: {ex.Message}";
    //    }
    //}

    private async Task LoadLookupsAsync(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            Suppliers.Clear();
            Materials.Clear();
            Transporters.Clear();

            FilteredSuppliers.Clear();
            FilteredMaterials.Clear();
            FilteredTransporters.Clear();

            var suppliersTask = _masterDataCache.EnsureSuppliersLoadedAsync(cancellationToken);
            var materialsTask = _masterDataCache.EnsureMaterialsLoadedAsync(cancellationToken);
            var transportersTask = _transactionService.GetActiveTransportersAsync(cancellationToken);
            await Task.WhenAll(suppliersTask, materialsTask, transportersTask);
            var transporters = await transportersTask;
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var item in transporters.OrderBy(x => x.Name))
                Transporters.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });

            ApplyAllLookupFilters();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "First weight lookup load failed", nameof(LoadLookupsAsync));
            StatusMessage = "Supplier and Material lookup data could not be loaded.";
            throw;
        }
    }

    private async Task LoadCameraFeedsAsync(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            CameraFeeds.Clear();

            var cctvEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.Cctv);
            if (!cctvEnabled)
            {
                IsCameraSectionVisible = false;
                return;
            }

            var cameras = await _transactionService.GetActiveCamerasAsync(cancellationToken);

            foreach (var item in cameras.OrderBy(x => x.Id))
            {
                CameraFeeds.Add(new CameraFeedItem
                {
                    CameraId = item.Id,
                    CameraTitle = item.Title
                });
            }

            IsCameraSectionVisible = CameraFeeds.Count > 0;
            OnPropertyChanged(nameof(CameraColumns));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "First weight camera load failed", nameof(LoadCameraFeedsAsync));
            IsCameraSectionVisible = false;
            StatusMessage = $"Failed to load cameras: {ex.Message}";
        }
    }

    private async Task<PartyLookupItem?> ResolveTransporterAsync(CancellationToken cancellationToken)
    {
        var text = TransporterText?.Trim();
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var existing = Transporters.FirstOrDefault(x =>
            string.Equals(x?.Name, text, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            SelectedTransporter = existing;
            return existing;
        }

        var created = await _transactionService.EnsureTransporterAsync(text, cancellationToken);
        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

        Transporters.Insert(0, item);
        EnsureFilteredLookupContains(FilteredTransporters, item, item.Name);

        try
        {
            _isProgrammaticTransporterSelection = true;
            SelectedTransporter = item;
        }
        finally
        {
            _isProgrammaticTransporterSelection = false;
        }

        return item;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await _saveLock.WaitAsync(0))
            return;

        if (!_saveLifecycle.TryBegin())
        {
            _saveLock.Release();
            return;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
        var token = linkedCts.Token;
        string? supplierName = null;
        string? materialName = null;
        string? fullJobNo = null;

        try
        {
            IsBusy = true;
            StatusMessage = string.Empty;
            token.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(VehicleNumber))
            {
                StatusMessage = "Vehicle number is missing.";
                return;
            }

            if (!IsGatePassRequirementMet)
            {
                StatusMessage = GatePassSaveBlockedMessage;
                return;
            }

            var supplier = SelectedSupplier ?? FindSupplierLookup(SupplierText);
            supplierName = supplier?.Name ?? NormalizeLookupText(SupplierText);
            if (supplierName is null)
            {
                StatusMessage = "Supplier is required.";
                return;
            }

            var material = SelectedMaterial ?? FindMaterialLookup(MaterialText);
            materialName = material?.Name ?? NormalizeLookupText(MaterialText);
            if (materialName is null)
            {
                StatusMessage = "Material is required.";
                return;
            }

            var transporter = await ResolveTransporterAsync(token);

            if (LiveWeight <= 0)
            {
                StatusMessage = "Weight is not available.";
                return;
            }

            if (_printMode == TicketPrintMode.None)
            {
                StatusMessage = "Select print mode.";
                return;
            }

            if (!string.IsNullOrWhiteSpace(JobRunningNumber))
            {
                if (!DimoJobNumberHelper.TryBuild(
                        JobFinancialYear,
                        JobRunningNumber,
                        out fullJobNo,
                        out var jobNoError))
                {
                    StatusMessage = jobNoError ?? "Invalid Job No.";
                    return;
                }
            }

            var poNumber = string.IsNullOrWhiteSpace(PurchaseOrderNumber)
                ? null
                : PurchaseOrderNumber.Trim();

            if (poNumber is not null && poNumber.Length > 100)
            {
                StatusMessage = "PO Number cannot exceed 100 characters.";
                return;
            }

            if (!TryGetBagLines(out var bagLines))
            {
                StatusMessage = "Select an active Bag Type and positive Count for each line, without duplicates.";
                return;
            }

            var command = new CreateFirstWeightCommand
            {
                TransactionNumber = TransactionNumber,
                VehicleNumber = VehicleNumber,
                DirectionType = _direction,

                DirectionOptionId = SelectedDirectionOption?.Id,
                DirectionOptionName = SelectedDirectionOption?.Name,
                GatePassVerificationId = _verification?.Id,

                SupplierId = supplier?.Id ?? 0,
                SupplierName = supplierName,
                MaterialId = material?.Id ?? 0,
                MaterialName = materialName,
                TransporterId = transporter?.Id,
                DriverId = null,
                DriverName = string.IsNullOrWhiteSpace(DriverName) ? null : DriverName.Trim(),
                JobNo = fullJobNo,
                PurchaseOrderNumber = poNumber,
                BagLines = bagLines,
                Remarks = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                ManualWeight = null,
                IsManualEntry = false,
                AutoPrintFirstWeight = AutoPrintFirstWeight,
                CaptureSnapshots = IsCameraSectionVisible && CameraFeeds.Any(),
                PrintMode = _printMode
            };

            var result = await _transactionService.CreateFirstWeightAsync(command, token);
            if (!result.IsSuccess)
            {
                StatusMessage = string.IsNullOrWhiteSpace(result.Error)
                    ? "Could not save first weight. The software will remain open."
                    : result.Error;

                if (!IsDisposed)
                {
                    MessageBox.Show(
                        StatusMessage,
                        "TruckMate",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }

                return;
            }

            // Committed: from here Save can never run again for this window, whatever happens to the UI steps below.
            _saveLifecycle.MarkCompleted();

            if (result.Value is not null)
            {
                var savedSupplier = _masterDataCache.GetSuppliers()
                    .FirstOrDefault(x => x.Id == result.Value.SupplierId);
                if (savedSupplier is not null)
                    SelectedSupplier = new PartyLookupItem
                    {
                        Id = savedSupplier.Id,
                        Code = savedSupplier.Code,
                        Name = savedSupplier.Name
                    };

                var savedMaterial = _masterDataCache.GetMaterials()
                    .FirstOrDefault(x => x.Id == result.Value.MaterialId);
                if (savedMaterial is not null)
                    SelectedMaterial = new PartyLookupItem
                    {
                        Id = savedMaterial.Id,
                        Code = savedMaterial.Code,
                        Name = savedMaterial.Name
                    };
            }

            StatusMessage = result.Warnings.Count > 0
                ? $"First weight saved successfully. {string.Join(" ", result.Warnings)}"
                : "First weight saved successfully.";

            if (!IsDisposed)
            {
                MessageBox.Show(
                    StatusMessage,
                    "TruckMate",
                    MessageBoxButton.OK,
                    result.Warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }

            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(
                ex,
                "First weight save failed",
                nameof(SaveAsync),
                new ExceptionLogContext
                {
                    MethodName = nameof(SaveAsync),
                    TransactionNumber = TransactionNumber,
                    VehicleNumber = VehicleNumber
                }.Add("SupplierName", supplierName)
                 .Add("SelectedSupplierId", SelectedSupplier?.Id)
                 .Add("SelectedSupplierName", SelectedSupplier?.Name)
                 .Add("MaterialName", materialName)
                 .Add("SelectedMaterialId", SelectedMaterial?.Id)
                 .Add("SelectedMaterialName", SelectedMaterial?.Name)
                 .Add("FirstWeight", LiveWeight)
                 .Add("Direction", _direction)
                 .Add("JobNo", fullJobNo)
                 .Add("IsBusy", IsBusy));

            StatusMessage = "Could not save first weight. The software will remain open.";

            if (!IsDisposed)
            {
                MessageBox.Show(
                    StatusMessage,
                    "TruckMate",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        finally
        {
            _saveLifecycle.EndAttempt();
            IsBusy = false;
            _saveLock.Release();
        }
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        (SaveCommand as AsyncRelayCommand)?.Cancel();
        _supplierSearchCts?.Cancel();
        _supplierSearchCts?.Dispose();
        _materialSearchCts?.Cancel();
        _materialSearchCts?.Dispose();
        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;

        base.Dispose();
    }

    private Task LogExceptionAsync(
        Exception exception,
        string title,
        string source,
        ExceptionLogContext? context = null)
    {
        return LogSafelyAsync(_exceptionLogger, exception, title, source, context);
    }
}

public sealed class PartyLookupItem
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DisplayText => string.IsNullOrWhiteSpace(Code) ? Name : $"{Code} - {Name}";

    public override string ToString() => DisplayText;
}

public sealed class CameraFeedItem
{
    public int CameraId { get; set; }
    public string CameraTitle { get; set; } = string.Empty;
}



//using System;
//using System.Collections.ObjectModel;
//using System.Linq;
//using System.Threading;
//using System.Threading.Tasks;
//using System.Windows;
//using System.Windows.Input;
//using TruckMate.Application.Abstractions.Hardware;
//using TruckMate.Application.Abstractions.System;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Features.Settings.Services;
//using TruckMate.Application.Features.Transactions.Commands;
//using TruckMate.Application.Features.Transactions.Services;
//using TruckMate.Application.Hardware.Models;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;

//namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

//public sealed class FirstWeightViewModel : ViewModelBase, IDisposable
//{
//    private readonly TransactionApplicationService _transactionService;
//    private readonly SystemSettingsManagementService _settingsService;
//    private readonly IIndicatorStateStore _indicatorStateStore;
//    private readonly IExceptionLogger _exceptionLogger;
//    private readonly SemaphoreSlim _initializeLock = new(1, 1);
//    private readonly SemaphoreSlim _saveLock = new(1, 1);

//    private string _transactionNumber = string.Empty;
//    private bool _isGr = true;
//    private string _vehicleNumber = string.Empty;

//    private PartyLookupItem? _selectedSupplier;
//    private PartyLookupItem? _selectedMaterial;
//    private PartyLookupItem? _selectedTransporter;

//    private string _supplierText = string.Empty;
//    private string _materialText = string.Empty;
//    private string _transporterText = string.Empty;

//    private string _driverName = string.Empty;
//    private string _remark = string.Empty;
//    private decimal _liveWeight;
//    private string _statusMessage = string.Empty;
//    private bool _isCameraSectionVisible = true;
//    private bool _isBusy;
//    private bool _isLookupLoaded;

//    private string _currentWeight = "0";
//    private bool _isWeightStable;
//    private string _indicatorHealthStatus = TruckMate.Domain.Enums.IndicatorHealthStatus.Offline.ToString();
//    private TicketPrintMode _printMode = TicketPrintMode.Split;
//    private bool _autoPrintFirstWeight = true;

//    private readonly EventHandler<IndicatorReading> _readingChangedHandler;

//    public ObservableCollection<DirectionOptionDto> AllDirectionOptions { get; } = new();
//    public ObservableCollection<DirectionOptionDto> FilteredDirectionOptions { get; } = new();

//    private DirectionOptionDto? _selectedDirectionOption;
//    public DirectionOptionDto? SelectedDirectionOption
//    {
//        get => _selectedDirectionOption;
//        set => SetProperty(ref _selectedDirectionOption, value);
//    }

//    public FirstWeightViewModel(
//        TransactionApplicationService transactionService,
//        SystemSettingsManagementService settingsService,
//        IIndicatorStateStore indicatorStateStore,
//        IExceptionLogger exceptionLogger)
//    {
//        _transactionService = transactionService ?? throw new ArgumentNullException(nameof(transactionService));
//        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
//        _indicatorStateStore = indicatorStateStore ?? throw new ArgumentNullException(nameof(indicatorStateStore));
//        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

//        SaveCommand = new AsyncRelayCommand(SaveAsync, CanSave);

//        var current = _indicatorStateStore.CurrentReading;
//        CurrentWeight = current.DisplayWeight;
//        LiveWeight = current.Weight;
//        IsWeightStable = IsUsableStableReading(current);
//        IndicatorHealthStatus = current.HealthStatus.ToString();

//        _readingChangedHandler = (_, reading) =>
//        {
//            if (IsDisposed)
//                return;

//            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
//            {
//                if (IsDisposed)
//                    return;

//                CurrentWeight = reading.DisplayWeight;
//                LiveWeight = reading.Weight;
//                IsWeightStable = IsUsableStableReading(reading);
//                IndicatorHealthStatus = reading.HealthStatus.ToString();
//            }));
//        };

//        _indicatorStateStore.ReadingChanged += _readingChangedHandler;

//        _ = LoadDirectionOptionsAsync();
//    }

//    public async Task InitializeForVehicleAsync(
//        string vehicleNumber,
//        TicketPrintMode printMode,
//        CancellationToken cancellationToken = default)
//    {
//        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
//        var token = linkedCts.Token;

//        await _initializeLock.WaitAsync(token);

//        try
//        {
//            VehicleNumber = vehicleNumber?.Trim().ToUpperInvariant() ?? string.Empty;
//            _printMode = printMode;

//            StatusMessage = string.Empty;
//            DriverName = string.Empty;
//            Remark = string.Empty;

//            SelectedSupplier = null;
//            SelectedMaterial = null;
//            SelectedTransporter = null;

//            SupplierText = string.Empty;
//            MaterialText = string.Empty;
//            TransporterText = string.Empty;

//            TransactionNumber = await _transactionService.GenerateTransactionNumberAsync(token);
//            LiveWeight = 0m;

//            IsGr = true;

//            if (!_isLookupLoaded)
//            {
//                await LoadLookupsAsync(token);
//                await LoadCameraFeedsAsync(token);
//                _isLookupLoaded = true;
//            }
//        }
//        finally
//        {
//            _initializeLock.Release();
//        }
//    }

//    public string TransactionNumber
//    {
//        get => _transactionNumber;
//        set => SetProperty(ref _transactionNumber, value);
//    }

//    public bool IsGr
//    {
//        get => _isGr;
//        set
//        {
//            if (!value)
//                return;

//            if (SetProperty(ref _isGr, true))
//            {
//                OnPropertyChanged(nameof(IsGd));
//                FilterDirectionOptions();
//            }
//        }
//    }

//    public bool IsGd
//    {
//        get => !_isGr;
//        set
//        {
//            if (!value)
//                return;

//            if (SetProperty(ref _isGr, false, nameof(IsGr)))
//            {
//                OnPropertyChanged(nameof(IsGd));
//                FilterDirectionOptions();
//            }
//        }
//    }

//    public string VehicleNumber
//    {
//        get => _vehicleNumber;
//        set => SetProperty(ref _vehicleNumber, value);
//    }

//    public PartyLookupItem? SelectedSupplier
//    {
//        get => _selectedSupplier;
//        set
//        {
//            if (SetProperty(ref _selectedSupplier, value) && value is not null)
//                SupplierText = value.Name;
//        }
//    }

//    public PartyLookupItem? SelectedMaterial
//    {
//        get => _selectedMaterial;
//        set
//        {
//            if (SetProperty(ref _selectedMaterial, value) && value is not null)
//                MaterialText = value.Name;
//        }
//    }

//    public PartyLookupItem? SelectedTransporter
//    {
//        get => _selectedTransporter;
//        set
//        {
//            if (SetProperty(ref _selectedTransporter, value) && value is not null)
//                TransporterText = value.Name;
//        }
//    }

//    public string SupplierText
//    {
//        get => _supplierText;
//        set
//        {
//            if (SetProperty(ref _supplierText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedSupplier, null, nameof(SelectedSupplier));
//                    return;
//                }

//                var matched = Suppliers.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedSupplier, matched, nameof(SelectedSupplier));
//            }
//        }
//    }

//    public string MaterialText
//    {
//        get => _materialText;
//        set
//        {
//            if (SetProperty(ref _materialText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedMaterial, null, nameof(SelectedMaterial));
//                    return;
//                }

//                var matched = Materials.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedMaterial, matched, nameof(SelectedMaterial));
//            }
//        }
//    }

//    public string TransporterText
//    {
//        get => _transporterText;
//        set
//        {
//            if (SetProperty(ref _transporterText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedTransporter, null, nameof(SelectedTransporter));
//                    return;
//                }

//                var matched = Transporters.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedTransporter, matched, nameof(SelectedTransporter));
//            }
//        }
//    }

//    public string DriverName
//    {
//        get => _driverName;
//        set => SetProperty(ref _driverName, value);
//    }

//    public string Remark
//    {
//        get => _remark;
//        set => SetProperty(ref _remark, value);
//    }

//    public decimal LiveWeight
//    {
//        get => _liveWeight;
//        set => SetProperty(ref _liveWeight, value);
//    }

//    public string StatusMessage
//    {
//        get => _statusMessage;
//        set => SetProperty(ref _statusMessage, value);
//    }

//    public bool IsCameraSectionVisible
//    {
//        get => _isCameraSectionVisible;
//        set => SetProperty(ref _isCameraSectionVisible, value);
//    }

//    public bool IsBusy
//    {
//        get => _isBusy;
//        set
//        {
//            if (SetProperty(ref _isBusy, value) && SaveCommand is AsyncRelayCommand asyncCommand)
//                asyncCommand.RaiseCanExecuteChanged();
//        }
//    }

//    public string CurrentWeight
//    {
//        get => _currentWeight;
//        set => SetProperty(ref _currentWeight, value);
//    }

//    public bool IsWeightStable
//    {
//        get => _isWeightStable;
//        set => SetProperty(ref _isWeightStable, value);
//    }

//    public string IndicatorHealthStatus
//    {
//        get => _indicatorHealthStatus;
//        set => SetProperty(ref _indicatorHealthStatus, value);
//    }

//    public int CameraColumns
//    {
//        get
//        {
//            var count = CameraFeeds.Count;
//            if (count <= 1) return 1;
//            return 2;
//        }
//    }

//    public ObservableCollection<PartyLookupItem> Suppliers { get; } = new();
//    public ObservableCollection<PartyLookupItem> Materials { get; } = new();
//    public ObservableCollection<PartyLookupItem> Transporters { get; } = new();
//    public ObservableCollection<CameraFeedItem> CameraFeeds { get; } = new();

//    public ICommand SaveCommand { get; }

//    public bool AutoPrintFirstWeight
//    {
//        get => _autoPrintFirstWeight;
//        set => SetProperty(ref _autoPrintFirstWeight, value);
//    }

//    private bool CanSave() => !IsBusy;

//    private static bool IsUsableStableReading(IndicatorReading reading)
//    {
//        return reading.IsOnline &&
//               reading.HealthStatus == TruckMate.Domain.Enums.IndicatorHealthStatus.Online &&
//               reading.IsStable;
//    }

//    private async Task LoadDirectionOptionsAsync()
//    {
//        try
//        {
//            var list = await _transactionService.GetDirectionOptionsAsync(CancellationToken.None);

//            AllDirectionOptions.Clear();

//            foreach (var item in list)
//                AllDirectionOptions.Add(item);

//            FilterDirectionOptions();
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "Direction options load failed", nameof(LoadDirectionOptionsAsync));
//            StatusMessage = "Failed to load IN/OUT type options.";
//        }
//    }

//    private void FilterDirectionOptions()
//    {
//        FilteredDirectionOptions.Clear();

//        var currentDirection = IsGr ? DirectionType.GR : DirectionType.GD;

//        var filtered = AllDirectionOptions
//            .Where(x => x.DirectionType == currentDirection)
//            .OrderBy(x => x.Id)
//            .ToList();

//        foreach (var option in filtered)
//            FilteredDirectionOptions.Add(option);

//        SelectedDirectionOption = FilteredDirectionOptions.FirstOrDefault();
//    }

//    private async Task LoadLookupsAsync(CancellationToken cancellationToken)
//    {
//        try
//        {
//            cancellationToken.ThrowIfCancellationRequested();

//            Suppliers.Clear();
//            Materials.Clear();
//            Transporters.Clear();

//            var suppliers = await _transactionService.GetActiveSuppliersAsync(cancellationToken);
//            var materials = await _transactionService.GetActiveMaterialsAsync(cancellationToken);
//            var transporters = await _transactionService.GetActiveTransportersAsync(cancellationToken);

//            foreach (var item in suppliers.OrderBy(x => x.Name))
//                Suppliers.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });

//            foreach (var item in materials.OrderBy(x => x.Name))
//                Materials.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });

//            foreach (var item in transporters.OrderBy(x => x.Name))
//                Transporters.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "First weight lookup load failed", nameof(LoadLookupsAsync));
//            StatusMessage = $"Failed to load lookup data: {ex.Message}";
//        }
//    }

//    private async Task LoadCameraFeedsAsync(CancellationToken cancellationToken)
//    {
//        try
//        {
//            cancellationToken.ThrowIfCancellationRequested();

//            CameraFeeds.Clear();

//            var cctvEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.Cctv);
//            if (!cctvEnabled)
//            {
//                IsCameraSectionVisible = false;
//                return;
//            }

//            var cameras = await _transactionService.GetActiveCamerasAsync(cancellationToken);

//            foreach (var item in cameras.OrderBy(x => x.Id))
//            {
//                CameraFeeds.Add(new CameraFeedItem
//                {
//                    CameraId = item.Id,
//                    CameraTitle = item.Title
//                });
//            }

//            IsCameraSectionVisible = CameraFeeds.Count > 0;
//            OnPropertyChanged(nameof(CameraColumns));
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "First weight camera load failed", nameof(LoadCameraFeedsAsync));
//            IsCameraSectionVisible = false;
//            StatusMessage = $"Failed to load cameras: {ex.Message}";
//        }
//    }

//    private async Task<PartyLookupItem?> ResolveSupplierAsync(CancellationToken cancellationToken)
//    {
//        var text = SupplierText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Suppliers.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedSupplier = existing;
//            SupplierText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureSupplierAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Suppliers.Insert(0, item);
//        SelectedSupplier = item;
//        SupplierText = item.Name;

//        return item;
//    }

//    private async Task<PartyLookupItem?> ResolveMaterialAsync(CancellationToken cancellationToken)
//    {
//        var text = MaterialText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Materials.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedMaterial = existing;
//            MaterialText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureMaterialAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Materials.Insert(0, item);
//        SelectedMaterial = item;
//        MaterialText = item.Name;

//        return item;
//    }

//    private async Task<PartyLookupItem?> ResolveTransporterAsync(CancellationToken cancellationToken)
//    {
//        var text = TransporterText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Transporters.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedTransporter = existing;
//            TransporterText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureTransporterAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Transporters.Insert(0, item);
//        SelectedTransporter = item;
//        TransporterText = item.Name;

//        return item;
//    }

//    private async Task SaveAsync(CancellationToken cancellationToken)
//    {
//        if (!await _saveLock.WaitAsync(0))
//            return;

//        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
//        var token = linkedCts.Token;

//        try
//        {
//            IsBusy = true;
//            StatusMessage = string.Empty;
//            token.ThrowIfCancellationRequested();

//            if (string.IsNullOrWhiteSpace(VehicleNumber))
//            {
//                StatusMessage = "Vehicle number is missing.";
//                return;
//            }

//            if (SelectedDirectionOption is null)
//            {
//                StatusMessage = "Please select Type.";
//                return;
//            }

//            var supplier = await ResolveSupplierAsync(token);
//            if (supplier is null)
//            {
//                StatusMessage = "Supplier is required.";
//                return;
//            }

//            var material = await ResolveMaterialAsync(token);
//            if (material is null)
//            {
//                StatusMessage = "Material is required.";
//                return;
//            }

//            var transporter = await ResolveTransporterAsync(token);

//            if (LiveWeight <= 0)
//            {
//                StatusMessage = "Weight is not available.";
//                return;
//            }

//            if (_printMode == TicketPrintMode.None)
//            {
//                StatusMessage = "Select print mode.";
//                return;
//            }

//            var command = new CreateFirstWeightCommand
//            {
//                TransactionNumber = TransactionNumber,
//                VehicleNumber = VehicleNumber,
//                DirectionType = IsGr ? DirectionType.GR : DirectionType.GD,

//                DirectionOptionId = SelectedDirectionOption.Id,
//                DirectionOptionName = SelectedDirectionOption.Name,

//                SupplierId = supplier.Id,
//                MaterialId = material.Id,
//                TransporterId = transporter?.Id,
//                DriverId = null,
//                DriverName = string.IsNullOrWhiteSpace(DriverName) ? null : DriverName.Trim(),
//                Remarks = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
//                ManualWeight = null,
//                IsManualEntry = false,
//                AutoPrintFirstWeight = AutoPrintFirstWeight,
//                CaptureSnapshots = IsCameraSectionVisible && CameraFeeds.Any(),
//                PrintMode = _printMode
//            };

//            var result = await _transactionService.CreateFirstWeightAsync(command, token);
//            if (!result.IsSuccess)
//            {
//                StatusMessage = result.Error ?? "Failed to save first weight.";
//                return;
//            }

//            StatusMessage = result.Warnings.Count > 0
//                ? $"First weight saved successfully. {string.Join(" ", result.Warnings)}"
//                : "First weight saved successfully.";

//            if (!IsDisposed)
//            {
//                MessageBox.Show(
//                    StatusMessage,
//                    "TruckMate",
//                    MessageBoxButton.OK,
//                    result.Warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
//            }
//        }
//        catch (OperationCanceledException)
//        {
//            StatusMessage = string.Empty;
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(
//                ex,
//                "First weight save failed",
//                nameof(SaveAsync),
//                new ExceptionLogContext
//                {
//                    MethodName = nameof(SaveAsync),
//                    TransactionNumber = TransactionNumber,
//                    VehicleNumber = VehicleNumber
//                });

//            StatusMessage = "First weight save failed. The error was logged.";
//        }
//        finally
//        {
//            IsBusy = false;
//            _saveLock.Release();
//        }
//    }

//    public override void Dispose()
//    {
//        if (IsDisposed)
//            return;

//        (SaveCommand as AsyncRelayCommand)?.Cancel();

//        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;

//        base.Dispose();
//    }

//    private Task LogExceptionAsync(
//        Exception exception,
//        string title,
//        string source,
//        ExceptionLogContext? context = null)
//    {
//        return LogSafelyAsync(_exceptionLogger, exception, title, source, context);
//    }
//}

//public sealed class PartyLookupItem
//{
//    public int Id { get; set; }
//    public string Name { get; set; } = string.Empty;

//    public override string ToString() => Name;
//}

//public sealed class CameraFeedItem
//{
//    public int CameraId { get; set; }
//    public string CameraTitle { get; set; } = string.Empty;
//}




//using System;
//using System.Collections.ObjectModel;
//using System.Linq;
//using System.Threading;
//using System.Threading.Tasks;
//using System.Windows;
//using System.Windows.Input;
//using TruckMate.Application.Abstractions.Hardware;
//using TruckMate.Application.Abstractions.System;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Features.Settings.Services;
//using TruckMate.Application.Features.Transactions.Commands;
//using TruckMate.Application.Features.Transactions.Services;
//using TruckMate.Application.Hardware.Models;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;
//using System.Collections.ObjectModel;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

//public sealed class FirstWeightViewModel : ViewModelBase, IDisposable
//{
//    private readonly TransactionApplicationService _transactionService;
//    private readonly SystemSettingsManagementService _settingsService;
//    private readonly IIndicatorStateStore _indicatorStateStore;
//    private readonly IExceptionLogger _exceptionLogger;
//    private readonly SemaphoreSlim _initializeLock = new(1, 1);
//    private readonly SemaphoreSlim _saveLock = new(1, 1);

//    private string _transactionNumber = string.Empty;
//    private bool _isGr = true;
//    private string _vehicleNumber = string.Empty;

//    private PartyLookupItem? _selectedSupplier;
//    private PartyLookupItem? _selectedMaterial;
//    private PartyLookupItem? _selectedTransporter;

//    private string _supplierText = string.Empty;
//    private string _materialText = string.Empty;
//    private string _transporterText = string.Empty;

//    private string _driverName = string.Empty;
//    private string _remark = string.Empty;
//    private decimal _liveWeight;
//    private string _statusMessage = string.Empty;
//    private bool _isCameraSectionVisible = true;
//    private bool _isBusy;
//    private bool _isLookupLoaded;

//    private string _currentWeight = "0";
//    private bool _isWeightStable;
//    private string _indicatorHealthStatus = TruckMate.Domain.Enums.IndicatorHealthStatus.Offline.ToString();
//    private TicketPrintMode _printMode = TicketPrintMode.Split;
//    private bool _autoPrintFirstWeight = true;
//    private readonly EventHandler<IndicatorReading> _readingChangedHandler;

//    public ObservableCollection<DirectionOptionDto> AllDirectionOptions { get; } = new();

//    public ObservableCollection<DirectionOptionDto> FilteredDirectionOptions { get; } = new();

//    private DirectionOptionDto? _selectedDirectionOption;
//    public DirectionOptionDto? SelectedDirectionOption
//    {
//        get => _selectedDirectionOption;
//        set => SetProperty(ref _selectedDirectionOption, value);
//    }

//    private DirectionType _selectedDirectionType = DirectionType.GR;

//    public DirectionType SelectedDirectionType
//    {
//        get => _selectedDirectionType;
//        set
//        {
//            if (_selectedDirectionType == value)
//                return;

//            _selectedDirectionType = value;
//            OnPropertyChanged();
//            FilterDirectionOptions();
//        }
//    }

//    public FirstWeightViewModel(
//        TransactionApplicationService transactionService,
//        SystemSettingsManagementService settingsService,
//        IIndicatorStateStore indicatorStateStore,
//        IExceptionLogger exceptionLogger)
//    {
//        _transactionService = transactionService ?? throw new ArgumentNullException(nameof(transactionService));
//        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
//        _indicatorStateStore = indicatorStateStore ?? throw new ArgumentNullException(nameof(indicatorStateStore));
//        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

//        SelectedDirectionType = DirectionType.GR; // default IN
//        _ = LoadDirectionOptionsAsync();

//        SaveCommand = new AsyncRelayCommand(SaveAsync, CanSave);

//        var current = _indicatorStateStore.CurrentReading;
//        CurrentWeight = current.DisplayWeight;
//        LiveWeight = current.Weight;
//        IsWeightStable = IsUsableStableReading(current);
//        IndicatorHealthStatus = current.HealthStatus.ToString();

//        _readingChangedHandler = (_, reading) =>
//        {
//            if (IsDisposed)
//                return;

//            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
//            {
//                if (IsDisposed)
//                    return;

//                CurrentWeight = reading.DisplayWeight;
//                LiveWeight = reading.Weight;
//                IsWeightStable = IsUsableStableReading(reading);
//                IndicatorHealthStatus = reading.HealthStatus.ToString();
//            }));
//        };

//        _indicatorStateStore.ReadingChanged += _readingChangedHandler;
//    }

//    public async Task InitializeForVehicleAsync(
//        string vehicleNumber,
//        TicketPrintMode printMode,
//        CancellationToken cancellationToken = default)
//    {
//        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
//        var token = linkedCts.Token;

//        await _initializeLock.WaitAsync(token);
//        try
//        {
//            VehicleNumber = vehicleNumber?.Trim().ToUpperInvariant() ?? string.Empty;
//            _printMode = printMode;

//            StatusMessage = string.Empty;
//            DriverName = string.Empty;
//            Remark = string.Empty;

//            SelectedSupplier = null;
//            SelectedMaterial = null;
//            SelectedTransporter = null;

//            SupplierText = string.Empty;
//            MaterialText = string.Empty;
//            TransporterText = string.Empty;

//            TransactionNumber = await _transactionService.GenerateTransactionNumberAsync(token);
//            LiveWeight = 0m;
//            IsGr = true;

//            if (!_isLookupLoaded)
//            {
//                await LoadLookupsAsync(token);
//                await LoadCameraFeedsAsync(token);
//                _isLookupLoaded = true;
//            }
//        }
//        finally
//        {
//            _initializeLock.Release();
//        }
//    }

//    public string TransactionNumber
//    {
//        get => _transactionNumber;
//        set => SetProperty(ref _transactionNumber, value);
//    }

//    public bool IsGr
//    {
//        get => DirectionType == DirectionType.GR;
//        set
//        {
//            if (!value)
//                return;

//            DirectionType = DirectionType.GR;

//            OnPropertyChanged();
//            OnPropertyChanged(nameof(IsGd));

//            FilterDirectionOptions();
//        }
//    }

//    public bool IsGd
//    {
//        get => DirectionType == DirectionType.GD;
//        set
//        {
//            if (!value)
//                return;

//            DirectionType = DirectionType.GD;

//            OnPropertyChanged();
//            OnPropertyChanged(nameof(IsGr));

//            FilterDirectionOptions();
//        }
//    }


//    public string VehicleNumber
//    {
//        get => _vehicleNumber;
//        set => SetProperty(ref _vehicleNumber, value);
//    }

//    public PartyLookupItem? SelectedSupplier
//    {
//        get => _selectedSupplier;
//        set
//        {
//            if (SetProperty(ref _selectedSupplier, value) && value is not null)
//            {
//                SupplierText = value.Name;
//            }
//        }
//    }

//    public PartyLookupItem? SelectedMaterial
//    {
//        get => _selectedMaterial;
//        set
//        {
//            if (SetProperty(ref _selectedMaterial, value) && value is not null)
//            {
//                MaterialText = value.Name;
//            }
//        }
//    }

//    public PartyLookupItem? SelectedTransporter
//    {
//        get => _selectedTransporter;
//        set
//        {
//            if (SetProperty(ref _selectedTransporter, value) && value is not null)
//            {
//                TransporterText = value.Name;
//            }
//        }
//    }

//    public string SupplierText
//    {
//        get => _supplierText;
//        set
//        {
//            if (SetProperty(ref _supplierText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedSupplier, null, nameof(SelectedSupplier));
//                    return;
//                }

//                var matched = Suppliers.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedSupplier, matched, nameof(SelectedSupplier));
//            }
//        }
//    }

//    public string MaterialText
//    {
//        get => _materialText;
//        set
//        {
//            if (SetProperty(ref _materialText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedMaterial, null, nameof(SelectedMaterial));
//                    return;
//                }

//                var matched = Materials.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedMaterial, matched, nameof(SelectedMaterial));
//            }
//        }
//    }

//    public string TransporterText
//    {
//        get => _transporterText;
//        set
//        {
//            if (SetProperty(ref _transporterText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedTransporter, null, nameof(SelectedTransporter));
//                    return;
//                }

//                var matched = Transporters.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedTransporter, matched, nameof(SelectedTransporter));
//            }
//        }
//    }

//    public string DriverName
//    {
//        get => _driverName;
//        set => SetProperty(ref _driverName, value);
//    }

//    public string Remark
//    {
//        get => _remark;
//        set => SetProperty(ref _remark, value);
//    }

//    public decimal LiveWeight
//    {
//        get => _liveWeight;
//        set => SetProperty(ref _liveWeight, value);
//    }

//    public string StatusMessage
//    {
//        get => _statusMessage;
//        set => SetProperty(ref _statusMessage, value);
//    }

//    public bool IsCameraSectionVisible
//    {
//        get => _isCameraSectionVisible;
//        set => SetProperty(ref _isCameraSectionVisible, value);
//    }

//    public bool IsBusy
//    {
//        get => _isBusy;
//        set
//        {
//            if (SetProperty(ref _isBusy, value) && SaveCommand is AsyncRelayCommand asyncCommand)
//            {
//                asyncCommand.RaiseCanExecuteChanged();
//            }
//        }
//    }

//    public string CurrentWeight
//    {
//        get => _currentWeight;
//        set
//        {
//            _currentWeight = value;
//            OnPropertyChanged();
//        }
//    }

//    public bool IsWeightStable
//    {
//        get => _isWeightStable;
//        set
//        {
//            _isWeightStable = value;
//            OnPropertyChanged();
//        }
//    }

//    public string IndicatorHealthStatus
//    {
//        get => _indicatorHealthStatus;
//        set => SetProperty(ref _indicatorHealthStatus, value);
//    }

//    public int CameraColumns
//    {
//        get
//        {
//            var count = CameraFeeds.Count;
//            if (count <= 1) return 1;
//            if (count == 2) return 2;
//            return 2;
//        }
//    }

//    public ObservableCollection<PartyLookupItem> Suppliers { get; } = new();
//    public ObservableCollection<PartyLookupItem> Materials { get; } = new();
//    public ObservableCollection<PartyLookupItem> Transporters { get; } = new();
//    public ObservableCollection<CameraFeedItem> CameraFeeds { get; } = new();

//    public ICommand SaveCommand { get; }

//    public bool AutoPrintFirstWeight
//    {
//        get => _autoPrintFirstWeight;
//        set => SetProperty(ref _autoPrintFirstWeight, value);
//    }

//    private bool CanSave() => !IsBusy;

//    private static bool IsUsableStableReading(IndicatorReading reading)
//    {
//        return reading.IsOnline &&
//               reading.HealthStatus == TruckMate.Domain.Enums.IndicatorHealthStatus.Online &&
//               reading.IsStable;
//    }

//    private async Task LoadLookupsAsync(CancellationToken cancellationToken)
//    {
//        try
//        {
//            cancellationToken.ThrowIfCancellationRequested();
//            Suppliers.Clear();
//            Materials.Clear();
//            Transporters.Clear();

//            var suppliers = await _transactionService.GetActiveSuppliersAsync(cancellationToken);
//            var materials = await _transactionService.GetActiveMaterialsAsync(cancellationToken);
//            var transporters = await _transactionService.GetActiveTransportersAsync(cancellationToken);

//            foreach (var item in suppliers.OrderBy(x => x.Name))
//            {
//                Suppliers.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });
//            }

//            foreach (var item in materials.OrderBy(x => x.Name))
//            {
//                Materials.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });
//            }

//            foreach (var item in transporters.OrderBy(x => x.Name))
//            {
//                Transporters.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });
//            }
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "First weight lookup load failed", nameof(LoadLookupsAsync));
//            StatusMessage = $"Failed to load lookup data: {ex.Message}";
//        }
//    }

//    private async Task LoadDirectionOptionsAsync()
//    {
//        var list = await _transactionService.GetDirectionOptionsAsync(CancellationToken.None);

//        AllDirectionOptions.Clear();

//        foreach (var item in list)
//            AllDirectionOptions.Add(item);

//        FilterDirectionOptions();
//    }

//    private void FilterDirectionOptions()
//    {
//        FilteredDirectionOptions.Clear();

//        var filtered = AllDirectionOptions
//            .Where(x => x.DirectionType == DirectionType)
//            .OrderBy(x => x.Id)
//            .ToList();

//        foreach (var option in filtered)
//            FilteredDirectionOptions.Add(option);

//        SelectedDirectionOption = FilteredDirectionOptions.FirstOrDefault();
//    }

//    private async Task LoadCameraFeedsAsync(CancellationToken cancellationToken)
//    {
//        try
//        {
//            cancellationToken.ThrowIfCancellationRequested();
//            CameraFeeds.Clear();

//            var cctvEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.Cctv);
//            if (!cctvEnabled)
//            {
//                IsCameraSectionVisible = false;
//                return;
//            }

//            var cameras = await _transactionService.GetActiveCamerasAsync(cancellationToken);
//            foreach (var item in cameras.OrderBy(x => x.Id))
//            {
//                CameraFeeds.Add(new CameraFeedItem
//                {
//                    CameraId = item.Id,
//                    CameraTitle = item.Title
//                });
//            }

//            IsCameraSectionVisible = CameraFeeds.Count > 0;
//            OnPropertyChanged(nameof(CameraColumns));
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "First weight camera load failed", nameof(LoadCameraFeedsAsync));
//            IsCameraSectionVisible = false;
//            StatusMessage = $"Failed to load cameras: {ex.Message}";
//        }
//    }

//    private async Task<PartyLookupItem?> ResolveSupplierAsync(CancellationToken cancellationToken)
//    {
//        var text = SupplierText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Suppliers.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedSupplier = existing;
//            SupplierText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureSupplierAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Suppliers.Insert(0, item);
//        SelectedSupplier = item;
//        SupplierText = item.Name;

//        return item;
//    }

//    private async Task<PartyLookupItem?> ResolveMaterialAsync(CancellationToken cancellationToken)
//    {
//        var text = MaterialText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Materials.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedMaterial = existing;
//            MaterialText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureMaterialAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Materials.Insert(0, item);
//        SelectedMaterial = item;
//        MaterialText = item.Name;

//        return item;
//    }

//    private async Task<PartyLookupItem?> ResolveTransporterAsync(CancellationToken cancellationToken)
//    {
//        var text = TransporterText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Transporters.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedTransporter = existing;
//            TransporterText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureTransporterAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Transporters.Insert(0, item);
//        SelectedTransporter = item;
//        TransporterText = item.Name;

//        return item;
//    }

//    private async Task SaveAsync(CancellationToken cancellationToken)
//    {
//        if (!await _saveLock.WaitAsync(0))
//            return;

//        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
//        var token = linkedCts.Token;

//        try
//        {
//            IsBusy = true;
//            StatusMessage = string.Empty;
//            token.ThrowIfCancellationRequested();

//            if (string.IsNullOrWhiteSpace(VehicleNumber))
//            {
//                StatusMessage = "Vehicle number is missing.";
//                return;
//            }

//            var supplier = await ResolveSupplierAsync(token);
//            if (supplier is null)
//            {
//                StatusMessage = "Supplier is required.";
//                return;
//            }

//            var material = await ResolveMaterialAsync(token);
//            if (material is null)
//            {
//                StatusMessage = "Material is required.";
//                return;
//            }

//            var transporter = await ResolveTransporterAsync(token);

//            if (LiveWeight <= 0)
//            {
//                StatusMessage = "Weight is not available.";
//                return;
//            }

//            if (_printMode == TicketPrintMode.None)
//            {
//                StatusMessage = "Select print mode.";
//                return;
//            }

//            var command = new CreateFirstWeightCommand
//            {
//                TransactionNumber = TransactionNumber,
//                VehicleNumber = VehicleNumber,
//                DirectionType = IsGr ? DirectionType.GR : DirectionType.GD,
//                SupplierId = supplier.Id,
//                MaterialId = material.Id,
//                DirectionOptionId = SelectedDirectionOption?.Id,
//                DirectionOptionName = SelectedDirectionOption?.Name,
//                TransporterId = transporter?.Id,
//                DriverId = null,
//                DriverName = string.IsNullOrWhiteSpace(DriverName) ? null : DriverName.Trim(),
//                Remarks = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
//                ManualWeight = null,
//                IsManualEntry = false,
//                AutoPrintFirstWeight = AutoPrintFirstWeight,
//                CaptureSnapshots = IsCameraSectionVisible && CameraFeeds.Any(),
//                PrintMode = _printMode
//            };

//            var result = await _transactionService.CreateFirstWeightAsync(command, token);
//            if (!result.IsSuccess)
//            {
//                StatusMessage = result.Error ?? "Failed to save first weight.";
//                return;
//            }

//            StatusMessage = result.Warnings.Count > 0
//                ? $"First weight saved successfully. {string.Join(" ", result.Warnings)}"
//                : "First weight saved successfully.";

//            if (!IsDisposed)
//            {
//                MessageBox.Show(
//                    StatusMessage,
//                    "TruckMate",
//                    MessageBoxButton.OK,
//                    result.Warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
//            }
//        }
//        catch (OperationCanceledException)
//        {
//            StatusMessage = string.Empty;
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(
//                ex,
//                "First weight save failed",
//                nameof(SaveAsync),
//                new ExceptionLogContext
//                {
//                    MethodName = nameof(SaveAsync),
//                    TransactionNumber = TransactionNumber,
//                    VehicleNumber = VehicleNumber
//                });

//            StatusMessage = "First weight save failed. The error was logged.";
//        }
//        finally
//        {
//            IsBusy = false;
//            _saveLock.Release();
//        }
//    }

//    public override void Dispose()
//    {
//        if (IsDisposed)
//            return;

//        (SaveCommand as AsyncRelayCommand)?.Cancel();
//        base.Dispose();
//        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;
//    }

//    private async Task LogExceptionAsync(
//        Exception exception,
//        string title,
//        string source,
//        ExceptionLogContext? context = null)
//    {
//        await LogSafelyAsync(_exceptionLogger, exception, title, source, context);
//    }
//}

//public sealed class PartyLookupItem
//{
//    public int Id { get; set; }
//    public string Name { get; set; } = string.Empty;

//    public override string ToString() => Name;
//}

//public sealed class CameraFeedItem
//{
//    public int CameraId { get; set; }
//    public string CameraTitle { get; set; } = string.Empty;
//}



//using System;
//using System.Collections.ObjectModel;
//using System.Linq;
//using System.Threading;
//using System.Threading.Tasks;
//using System.Windows;
//using System.Windows.Input;
//using TruckMate.Application.Abstractions.Hardware;
//using TruckMate.Application.Abstractions.Mobile;
//using TruckMate.Application.Abstractions.System;
//using TruckMate.Application.Common;
//using TruckMate.Application.DTOs.Mobile;
//using TruckMate.Application.Features.Settings.Services;
//using TruckMate.Application.Features.Transactions.Commands;
//using TruckMate.Application.Features.Transactions.Services;
//using TruckMate.Application.Hardware.Models;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;

//namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

//public sealed class FirstWeightViewModel : ViewModelBase, IDisposable
//{
//    private readonly TransactionApplicationService _transactionService;
//    private readonly SystemSettingsManagementService _settingsService;
//    private readonly IIndicatorStateStore _indicatorStateStore;
//    private readonly IExceptionLogger _exceptionLogger;
//    private readonly SemaphoreSlim _initializeLock = new(1, 1);
//    private readonly SemaphoreSlim _saveLock = new(1, 1);



//    private string _transactionNumber = string.Empty;
//    private bool _isGr = true;
//    private string _vehicleNumber = string.Empty;

//    private PartyLookupItem? _selectedSupplier;
//    private PartyLookupItem? _selectedMaterial;
//    private PartyLookupItem? _selectedTransporter;

//    private string _supplierText = string.Empty;
//    private string _materialText = string.Empty;
//    private string _transporterText = string.Empty;

//    private string _driverName = string.Empty;
//    private string _remark = string.Empty;
//    private decimal _liveWeight;
//    private string _statusMessage = string.Empty;
//    private bool _isCameraSectionVisible = true;
//    private bool _isBusy;
//    private bool _isLookupLoaded;

//    private string _currentWeight = "0";
//    private bool _isWeightStable;
//    private string _indicatorHealthStatus = TruckMate.Domain.Enums.IndicatorHealthStatus.Offline.ToString();
//    private TicketPrintMode _printMode = TicketPrintMode.Split;
//    private readonly EventHandler<IndicatorReading> _readingChangedHandler;

//    public FirstWeightViewModel(
//        TransactionApplicationService transactionService,
//        SystemSettingsManagementService settingsService,
//        IIndicatorStateStore indicatorStateStore,
//        IExceptionLogger exceptionLogger)
//    {
//        _transactionService = transactionService ?? throw new ArgumentNullException(nameof(transactionService));
//        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
//        _indicatorStateStore = indicatorStateStore;
//        _exceptionLogger = exceptionLogger;

//        SaveCommand = new AsyncRelayCommand(SaveAsync, CanSave);


//        var current = _indicatorStateStore.CurrentReading;
//        CurrentWeight = current.DisplayWeight;
//        LiveWeight = current.Weight;
//        IsWeightStable = IsUsableStableReading(current);
//        IndicatorHealthStatus = current.HealthStatus.ToString();

//        _readingChangedHandler = (_, reading) =>
//        {
//            if (IsDisposed)
//                return;

//            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
//            {
//                if (IsDisposed)
//                    return;

//                CurrentWeight = reading.DisplayWeight;
//                LiveWeight = reading.Weight;
//                IsWeightStable = IsUsableStableReading(reading);
//                IndicatorHealthStatus = reading.HealthStatus.ToString();
//            }));
//        };
//        _indicatorStateStore.ReadingChanged += _readingChangedHandler;
//    }

//    public async Task InitializeForVehicleAsync(
//        string vehicleNumber,
//        TicketPrintMode printMode,
//        CancellationToken cancellationToken = default)
//    {
//        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
//        var token = linkedCts.Token;

//        await _initializeLock.WaitAsync(token);
//        try
//        {
//            VehicleNumber = vehicleNumber?.Trim().ToUpperInvariant() ?? string.Empty;
//            _printMode = printMode;

//            StatusMessage = string.Empty;
//            DriverName = string.Empty;
//            Remark = string.Empty;

//            SelectedSupplier = null;
//            SelectedMaterial = null;
//            SelectedTransporter = null;

//            SupplierText = string.Empty;
//            MaterialText = string.Empty;
//            TransporterText = string.Empty;

//            TransactionNumber = await _transactionService.GenerateTransactionNumberAsync(token);
//            LiveWeight = 0m;
//            IsGr = true;

//            if (!_isLookupLoaded)
//            {
//                await LoadLookupsAsync(token);
//                await LoadCameraFeedsAsync(token);
//                _isLookupLoaded = true;
//            }
//        }
//        finally
//        {
//            _initializeLock.Release();
//        }
//    }

//    public string TransactionNumber
//    {
//        get => _transactionNumber;
//        set => SetProperty(ref _transactionNumber, value);
//    }

//    public bool IsGr
//    {
//        get => _isGr;
//        set
//        {
//            if (SetProperty(ref _isGr, value))
//            {
//                OnPropertyChanged(nameof(IsGd));
//            }
//        }
//    }

//    public bool IsGd
//    {
//        get => !_isGr;
//        set
//        {
//            if (value == _isGr)
//            {
//                IsGr = !value;
//            }
//        }
//    }

//    public string VehicleNumber
//    {
//        get => _vehicleNumber;
//        set => SetProperty(ref _vehicleNumber, value);
//    }

//    public PartyLookupItem? SelectedSupplier
//    {
//        get => _selectedSupplier;
//        set
//        {
//            if (SetProperty(ref _selectedSupplier, value) && value is not null)
//            {
//                SupplierText = value.Name;
//            }
//        }
//    }

//    public PartyLookupItem? SelectedMaterial
//    {
//        get => _selectedMaterial;
//        set
//        {
//            if (SetProperty(ref _selectedMaterial, value) && value is not null)
//            {
//                MaterialText = value.Name;
//            }
//        }
//    }

//    public PartyLookupItem? SelectedTransporter
//    {
//        get => _selectedTransporter;
//        set
//        {
//            if (SetProperty(ref _selectedTransporter, value) && value is not null)
//            {
//                TransporterText = value.Name;
//            }
//        }
//    }

//    public string SupplierText
//    {
//        get => _supplierText;
//        set
//        {
//            if (SetProperty(ref _supplierText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedSupplier, null, nameof(SelectedSupplier));
//                    return;
//                }

//                var matched = Suppliers.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedSupplier, matched, nameof(SelectedSupplier));
//            }
//        }
//    }

//    public string MaterialText
//    {
//        get => _materialText;
//        set
//        {
//            if (SetProperty(ref _materialText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedMaterial, null, nameof(SelectedMaterial));
//                    return;
//                }

//                var matched = Materials.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedMaterial, matched, nameof(SelectedMaterial));
//            }
//        }
//    }

//    public string TransporterText
//    {
//        get => _transporterText;
//        set
//        {
//            if (SetProperty(ref _transporterText, value))
//            {
//                var normalized = value?.Trim() ?? string.Empty;

//                if (string.IsNullOrWhiteSpace(normalized))
//                {
//                    SetProperty(ref _selectedTransporter, null, nameof(SelectedTransporter));
//                    return;
//                }

//                var matched = Transporters.FirstOrDefault(x =>
//                    string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase));

//                SetProperty(ref _selectedTransporter, matched, nameof(SelectedTransporter));
//            }
//        }
//    }

//    public string DriverName
//    {
//        get => _driverName;
//        set => SetProperty(ref _driverName, value);
//    }

//    public string Remark
//    {
//        get => _remark;
//        set => SetProperty(ref _remark, value);
//    }

//    public decimal LiveWeight
//    {
//        get => _liveWeight;
//        set => SetProperty(ref _liveWeight, value);
//    }

//    public string StatusMessage
//    {
//        get => _statusMessage;
//        set => SetProperty(ref _statusMessage, value);
//    }

//    public bool IsCameraSectionVisible
//    {
//        get => _isCameraSectionVisible;
//        set => SetProperty(ref _isCameraSectionVisible, value);
//    }

//    public bool IsBusy
//    {
//        get => _isBusy;
//        set
//        {
//            if (SetProperty(ref _isBusy, value) && SaveCommand is AsyncRelayCommand asyncCommand)
//            {
//                asyncCommand.RaiseCanExecuteChanged();
//            }
//        }
//    }

//    public string CurrentWeight
//    {
//        get => _currentWeight;
//        set
//        {
//            _currentWeight = value;
//            OnPropertyChanged();
//        }
//    }

//    public bool IsWeightStable
//    {
//        get => _isWeightStable;
//        set
//        {
//            _isWeightStable = value;
//            OnPropertyChanged();
//        }
//    }

//    public string IndicatorHealthStatus
//    {
//        get => _indicatorHealthStatus;
//        set => SetProperty(ref _indicatorHealthStatus, value);
//    }

//    public int CameraColumns
//    {
//        get
//        {
//            var count = CameraFeeds.Count;

//            if (count <= 1)
//                return 1;

//            if (count == 2)
//                return 2;

//            return 2;
//        }
//    }

//    public ObservableCollection<PartyLookupItem> Suppliers { get; } = new();
//    public ObservableCollection<PartyLookupItem> Materials { get; } = new();
//    public ObservableCollection<PartyLookupItem> Transporters { get; } = new();
//    public ObservableCollection<CameraFeedItem> CameraFeeds { get; } = new();

//    public ICommand SaveCommand { get; }

//    private bool CanSave()
//    {
//        return !IsBusy;
//    }

//    private static bool IsUsableStableReading(IndicatorReading reading)
//    {
//        return reading.IsOnline &&
//               reading.HealthStatus == TruckMate.Domain.Enums.IndicatorHealthStatus.Online &&
//               reading.IsStable;
//    }

//    private async Task LoadLookupsAsync(CancellationToken cancellationToken)
//    {
//        try
//        {
//            cancellationToken.ThrowIfCancellationRequested();
//            Suppliers.Clear();
//            Materials.Clear();
//            Transporters.Clear();

//            var suppliers = await _transactionService.GetActiveSuppliersAsync(cancellationToken);
//            var materials = await _transactionService.GetActiveMaterialsAsync(cancellationToken);
//            var transporters = await _transactionService.GetActiveTransportersAsync(cancellationToken);

//            foreach (var item in suppliers.OrderBy(x => x.Name))
//            {
//                Suppliers.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });
//            }

//            foreach (var item in materials.OrderBy(x => x.Name))
//            {
//                Materials.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });
//            }

//            foreach (var item in transporters.OrderBy(x => x.Name))
//            {
//                Transporters.Add(new PartyLookupItem { Id = item.Id, Name = item.Name });
//            }
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "First weight lookup load failed", nameof(LoadLookupsAsync));
//            StatusMessage = $"Failed to load lookup data: {ex.Message}";
//        }
//    }

//    private async Task LoadCameraFeedsAsync(CancellationToken cancellationToken)
//    {
//        try
//        {
//            cancellationToken.ThrowIfCancellationRequested();
//            CameraFeeds.Clear();

//            var cctvEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.Cctv);
//            if (!cctvEnabled)
//            {
//                IsCameraSectionVisible = false;
//                return;
//            }

//            var cameras = await _transactionService.GetActiveCamerasAsync(cancellationToken);
//            foreach (var item in cameras.OrderBy(x => x.Id))
//            {
//                CameraFeeds.Add(new CameraFeedItem
//                {
//                    CameraId = item.Id,
//                    CameraTitle = item.Title
//                });
//            }

//            IsCameraSectionVisible = CameraFeeds.Count > 0;
//            OnPropertyChanged(nameof(CameraColumns));
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "First weight camera load failed", nameof(LoadCameraFeedsAsync));
//            IsCameraSectionVisible = false;
//            StatusMessage = $"Failed to load cameras: {ex.Message}";
//        }
//    }

//    private async Task<PartyLookupItem?> ResolveSupplierAsync(CancellationToken cancellationToken)
//    {
//        var text = SupplierText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Suppliers.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedSupplier = existing;
//            SupplierText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureSupplierAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Suppliers.Insert(0, item);
//        SelectedSupplier = item;
//        SupplierText = item.Name;

//        return item;
//    }

//    private async Task<PartyLookupItem?> ResolveMaterialAsync(CancellationToken cancellationToken)
//    {
//        var text = MaterialText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Materials.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedMaterial = existing;
//            MaterialText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureMaterialAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Materials.Insert(0, item);
//        SelectedMaterial = item;
//        MaterialText = item.Name;

//        return item;
//    }

//    private async Task<PartyLookupItem?> ResolveTransporterAsync(CancellationToken cancellationToken)
//    {
//        var text = TransporterText?.Trim();
//        if (string.IsNullOrWhiteSpace(text))
//            return null;

//        var existing = Transporters.FirstOrDefault(x =>
//            string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));

//        if (existing is not null)
//        {
//            SelectedTransporter = existing;
//            TransporterText = existing.Name;
//            return existing;
//        }

//        var created = await _transactionService.EnsureTransporterAsync(text, cancellationToken);
//        var item = new PartyLookupItem { Id = created.Id, Name = created.Name };

//        Transporters.Insert(0, item);
//        SelectedTransporter = item;
//        TransporterText = item.Name;

//        return item;
//    }

//    private async Task SaveAsync(CancellationToken cancellationToken)
//    {
//        if (!await _saveLock.WaitAsync(0))
//            return;

//        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
//        var token = linkedCts.Token;

//        try
//        {
//            IsBusy = true;
//            StatusMessage = string.Empty;
//            token.ThrowIfCancellationRequested();

//            if (string.IsNullOrWhiteSpace(VehicleNumber))
//            {
//                StatusMessage = "Vehicle number is missing.";
//                return;
//            }

//            var supplier = await ResolveSupplierAsync(token);
//            if (supplier is null)
//            {
//                StatusMessage = "Supplier is required.";
//                return;
//            }

//            var material = await ResolveMaterialAsync(token);
//            if (material is null)
//            {
//                StatusMessage = "Material is required.";
//                return;
//            }

//            var transporter = await ResolveTransporterAsync(token);

//            if (LiveWeight <= 0)
//            {
//                StatusMessage = "Weight is not available.";
//                return;
//            }

//            if (_printMode == TicketPrintMode.None)
//            {
//                StatusMessage = "Select print mode.";
//                return;
//            }

//            var command = new CreateFirstWeightCommand
//            {
//                TransactionNumber = TransactionNumber,
//                VehicleNumber = VehicleNumber,
//                DirectionType = IsGr ? DirectionType.GR : DirectionType.GD,
//                SupplierId = supplier.Id,
//                MaterialId = material.Id,
//                TransporterId = transporter?.Id,
//                DriverId = null,
//                DriverName = string.IsNullOrWhiteSpace(DriverName) ? null : DriverName.Trim(),
//                Remarks = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
//                ManualWeight = null,
//                IsManualEntry = false,
//                AutoPrintFirstWeight = true,
//                CaptureSnapshots = IsCameraSectionVisible && CameraFeeds.Any(),
//                PrintMode = _printMode
//            };

//            var result = await _transactionService.CreateFirstWeightAsync(command, token);
//            if (!result.IsSuccess)
//            {
//                StatusMessage = result.Error ?? "Failed to save first weight.";
//                return;
//            }




//            StatusMessage = result.Warnings.Count > 0
//                ? $"First weight saved successfully. {string.Join(" ", result.Warnings)}"
//                : "First weight saved successfully.";

//            if (!IsDisposed)
//            {
//                MessageBox.Show(
//                    StatusMessage,
//                    "TruckMate",
//                    MessageBoxButton.OK,
//                    result.Warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
//            }
//        }
//        catch (OperationCanceledException)
//        {
//            StatusMessage = string.Empty;
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(
//                ex,
//                "First weight save failed",
//                nameof(SaveAsync),
//                new ExceptionLogContext
//                {
//                    MethodName = nameof(SaveAsync),
//                    TransactionNumber = TransactionNumber,
//                    VehicleNumber = VehicleNumber
//                });
//            StatusMessage = "First weight save failed. The error was logged.";
//        }
//        finally
//        {
//            IsBusy = false;
//            _saveLock.Release();
//        }
//    }

//    public override void Dispose()
//    {
//        if (IsDisposed)
//            return;

//        (SaveCommand as AsyncRelayCommand)?.Cancel();
//        base.Dispose();
//        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;
//    }

//    private async Task LogExceptionAsync(
//        Exception exception,
//        string title,
//        string source,
//        ExceptionLogContext? context = null)
//    {
//        await LogSafelyAsync(_exceptionLogger, exception, title, source, context);
//    }
//}

//public sealed class PartyLookupItem
//{
//    public int Id { get; set; }
//    public string Name { get; set; } = string.Empty;

//    public override string ToString() => Name;
//}

//public sealed class CameraFeedItem
//{
//    public int CameraId { get; set; }
//    public string CameraTitle { get; set; } = string.Empty;
//}
