using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

public sealed partial class SecondWeightViewModel : ViewModelBase, IDisposable
{
    private readonly TransactionApplicationService _transactionService;
    private readonly DialogService _dialogService;
    private readonly SystemSettingsManagementService _settingsService;
    private readonly IIndicatorStateStore _indicatorStateStore;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly EventHandler<IndicatorReading> _readingChangedHandler;

    private long _transactionId;
    private string _transactionNumber = string.Empty;
    private string _vehicleNumber = string.Empty;
    private string _supplierName = string.Empty;
    private string _materialName = string.Empty;
    private string _transporterName = string.Empty;
    private string _driverName = string.Empty;
    private string _jobNo = string.Empty;
    private string _purchaseOrderNumber = string.Empty;
    private QualityDeductionMode _qualityMode;
    private string _qualityPercentageText = string.Empty;
    private string _qualityQuantityText = string.Empty;
    private bool _isPurchaseOrderNumberLocked;
    private bool _isBagCountLocked;
    private string? _firstWeightPurchaseOrderNumber;
    private int? _firstWeightBagCount;
    private bool _hasPersistedBagLines;
    private bool _legacyBagCountRequiresType;
    private string? _appendRemarks;
    private decimal? _manualWeight;
    private bool _isManualEntry;
    // Consarc prints on demand (Manual Print / Reprint), never automatically after a weight.
    private bool _printFinalTicket = false;
    private bool _captureSnapshots = true;
    private bool _isBusy;
    private bool _isSaving;
    private decimal _firstWeight;
    private DateTime _firstWeightTime;
    private decimal _liveWeight;
    private decimal _netWeight;
    private string _saveStatusMessage = string.Empty;
    private bool _isCameraSectionVisible = true;
    private bool _isInitialized;
    private bool _isWeightStable;
    private string _indicatorHealthStatus = TruckMate.Domain.Enums.IndicatorHealthStatus.Offline.ToString();

    public SecondWeightViewModel(
        TransactionApplicationService transactionService,
        SystemSettingsManagementService settingsService,
        DialogService dialogService,
        IIndicatorStateStore indicatorStateStore,
        IExceptionLogger exceptionLogger)
    {
        _transactionService = transactionService ?? throw new ArgumentNullException(nameof(transactionService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _indicatorStateStore = indicatorStateStore ?? throw new ArgumentNullException(nameof(indicatorStateStore));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        SaveCommand = new AsyncRelayCommand(SaveAsync, CanSave);
        AddBagLineCommand = new RelayCommand(AddBagLine, () => !_legacyBagCountRequiresType);
        RemoveBagLineCommand = new RelayCommand<BagLineEntryViewModel>(RemoveBagLine);

        var current = _indicatorStateStore.CurrentReading;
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

                LiveWeight = reading.Weight;
                IsWeightStable = IsUsableStableReading(reading);
                IndicatorHealthStatus = reading.HealthStatus.ToString();
            }));
        };

        _indicatorStateStore.ReadingChanged += _readingChangedHandler;
    }

    public int CameraColumns
    {
        get
        {
            var count = CameraFeeds.Count;
            if (count <= 1) return 1;
            if (count == 2) return 2;
            return 2;
        }
    }

    public string TransactionNumber
    {
        get => _transactionNumber;
        set
        {
            if (SetProperty(ref _transactionNumber, value))
                RefreshSaveState();
        }
    }

    public string VehicleNumber
    {
        get => _vehicleNumber;
        set
        {
            if (SetProperty(ref _vehicleNumber, value))
                RefreshSaveState();
        }
    }

    public string SupplierName
    {
        get => _supplierName;
        set => SetProperty(ref _supplierName, value);
    }

    public string MaterialName
    {
        get => _materialName;
        set => SetProperty(ref _materialName, value);
    }

    public string TransporterName
    {
        get => _transporterName;
        set => SetProperty(ref _transporterName, value);
    }

    public string DriverName
    {
        get => _driverName;
        set => SetProperty(ref _driverName, value);
    }

    public string JobNo
    {
        get => _jobNo;
        set => SetProperty(ref _jobNo, value);
    }

    public string PurchaseOrderNumber
    {
        get => _purchaseOrderNumber;
        set
        {
            if (SetProperty(ref _purchaseOrderNumber, value))
            {
                ClearSaveStatusAfterUserEdit();
                RefreshSaveState();
            }
        }
    }

    public ObservableCollection<ActiveBagOptionDto> ActiveBagOptions { get; } = new();
    public ObservableCollection<BagLineEntryViewModel> BagLines { get; } = new();
    public RelayCommand AddBagLineCommand { get; }
    public RelayCommand<BagLineEntryViewModel> RemoveBagLineCommand { get; }
    public IReadOnlyList<QualityDeductionMode> QualityModes { get; } =
        new[] { QualityDeductionMode.None, QualityDeductionMode.Percentage, QualityDeductionMode.QuantityKilograms };

    public QualityDeductionMode QualityMode
    {
        get => _qualityMode;
        set
        {
            if (!SetProperty(ref _qualityMode, value)) return;
            QualityPercentageText = string.Empty;
            QualityQuantityText = string.Empty;
            OnPropertyChanged(nameof(IsPercentageMode));
            OnPropertyChanged(nameof(IsQuantityMode));
            RefreshSaveState();
        }
    }

    public bool IsPercentageMode => QualityMode == QualityDeductionMode.Percentage;
    public bool IsQuantityMode => QualityMode == QualityDeductionMode.QuantityKilograms;

    public string QualityPercentageText
    {
        get => _qualityPercentageText;
        set { if (SetProperty(ref _qualityPercentageText, value)) RefreshSaveState(); }
    }

    public string QualityQuantityText
    {
        get => _qualityQuantityText;
        set { if (SetProperty(ref _qualityQuantityText, value)) RefreshSaveState(); }
    }

    public decimal BagDeductionPreview => BagLines.Sum(x => x.DeductionKilograms);
    public decimal? NetAfterBagPreview =>
        (IsManualEntry ? ManualWeight.GetValueOrDefault() : LiveWeight) > 0m &&
        NetWeight >= BagDeductionPreview
        ? NetWeight - BagDeductionPreview : null;
    public decimal? QualityDeductionPreview => TryCalculatePreview(out var calculation)
        ? calculation!.QualityDeductionKilograms : null;
    public decimal? FinalNetPreview => TryCalculatePreview(out var calculation)
        ? calculation!.FinalNetKilograms : null;

    public bool IsPurchaseOrderNumberLocked
    {
        get => _isPurchaseOrderNumberLocked;
        set => SetProperty(ref _isPurchaseOrderNumberLocked, value);
    }

    public bool IsBagCountLocked
    {
        get => _isBagCountLocked;
        set => SetProperty(ref _isBagCountLocked, value);
    }

    public bool WasPurchaseOrderNumberProvidedAtFirstWeight => _firstWeightPurchaseOrderNumber is not null;

    public bool WasBagCountProvidedAtFirstWeight => _firstWeightBagCount.HasValue;

    public string CommercialDetailsHint
    {
        get
        {
            if (HasGatePass)
                return "ERP Gate Pass verified. Saving completes the transaction; the weights are sent to the ERP in the background.";
            if (WasPurchaseOrderNumberProvidedAtFirstWeight && WasBagCountProvidedAtFirstWeight)
                return "PO Number and First Weight Bag Types are locked.";
            if (WasPurchaseOrderNumberProvidedAtFirstWeight)
                return "PO Number is locked. Bag Types are optional.";
            if (WasBagCountProvidedAtFirstWeight)
                return "First Weight Bag Types are locked. PO Number is required before final save.";

            return "PO Number is required before final save. Bag Types are optional.";
        }
    }

    public decimal FirstWeight
    {
        get => _firstWeight;
        set
        {
            if (SetProperty(ref _firstWeight, value))
            {
                CalculateNet();
            }
        }
    }

    public DateTime FirstWeightTime
    {
        get => _firstWeightTime;
        set => SetProperty(ref _firstWeightTime, value);
    }

    public decimal LiveWeight
    {
        get => _liveWeight;
        set
        {
            if (SetProperty(ref _liveWeight, value))
            {
                CalculateNet();
                RefreshSaveState();
            }
        }
    }

    public decimal NetWeight
    {
        get => _netWeight;
        private set => SetProperty(ref _netWeight, value);
    }

    public string? AppendRemarks
    {
        get => _appendRemarks;
        set => SetProperty(ref _appendRemarks, value);
    }

    public decimal? ManualWeight
    {
        get => _manualWeight;
        set
        {
            if (SetProperty(ref _manualWeight, value))
            {
                CalculateNet();
                RefreshSaveState();
            }
        }
    }

    public bool IsManualEntry
    {
        get => _isManualEntry;
        set
        {
            if (SetProperty(ref _isManualEntry, value))
            {
                CalculateNet();
                RefreshSaveState();
            }
        }
    }

    public bool PrintFinalTicket
    {
        get => _printFinalTicket;
        set => SetProperty(ref _printFinalTicket, value);
    }

    public bool CaptureSnapshots
    {
        get => _captureSnapshots;
        set => SetProperty(ref _captureSnapshots, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
                RefreshSaveState();
        }
    }

    public bool IsSaving
    {
        get => _isSaving;
        set
        {
            if (SetProperty(ref _isSaving, value))
                RefreshSaveState();
        }
    }

    public string SaveStatusMessage
    {
        get => _saveStatusMessage;
        set
        {
            if (SetProperty(ref _saveStatusMessage, value))
                OnPropertyChanged(nameof(DisplayStatusMessage));
        }
    }

    public bool IsCameraSectionVisible
    {
        get => _isCameraSectionVisible;
        set => SetProperty(ref _isCameraSectionVisible, value);
    }

    public bool IsWeightStable
    {
        get => _isWeightStable;
        set
        {
            if (SetProperty(ref _isWeightStable, value))
                RefreshSaveState();
        }
    }

    public string IndicatorHealthStatus
    {
        get => _indicatorHealthStatus;
        set => SetProperty(ref _indicatorHealthStatus, value);
    }

    public ObservableCollection<CameraFeedItem> CameraFeeds { get; } = new();

    public AsyncRelayCommand SaveCommand { get; }

    public bool IsReadyToSave => CanSave();

    public string SaveReadinessMessage => GetSaveReadinessMessage();

    public string DisplayStatusMessage => string.IsNullOrWhiteSpace(SaveStatusMessage)
        ? SaveReadinessMessage
        : SaveStatusMessage;

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        LoadCameraFeedsAsync(skipIfInitialized: true, cancellationToken);

    public async Task<Result> InitializeForTransactionAsync(
        long transactionId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        var transaction = await _transactionService.GetPendingForSecondWeightAsync(
            transactionId,
            cancellationToken);
        if (!transaction.IsSuccess || transaction.Value is null)
            return Result.Failure(transaction.Error ?? "Pending transaction could not be loaded.");

        var activeBags = await _transactionService.GetActiveBagOptionsAsync(cancellationToken);
        if (!activeBags.IsSuccess || activeBags.Value is null)
            return Result.Failure(activeBags.Error ?? "Active Bag Types could not be loaded.");
        ActiveBagOptions.Clear();
        foreach (var bag in activeBags.Value)
            ActiveBagOptions.Add(bag);

        LoadPendingTransaction(transaction.Value);
        return Result.Success();
    }

    private readonly WeighingSaveLifecycle _saveLifecycle = new();

    /// <summary>True while the save is running; the window must refuse to close (X, Escape, Alt+F4).</summary>
    public bool IsCloseBlocked => _saveLifecycle.IsCloseBlocked;

    /// <summary>True once the second weight was saved. The window closes itself and Save Final stays disabled.</summary>
    public bool IsSaveCompleted => _saveLifecycle.IsCompleted;

    /// <summary>Raised after a successful save so the window can close itself.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Called by the window when the user tries to close during a save. Status text only, no dialog.</summary>
    public void NotifyCloseBlocked()
    {
        if (!string.Equals(SaveStatusMessage, WeighingSaveLifecycle.CloseBlockedMessage, StringComparison.Ordinal))
            SaveStatusMessage = WeighingSaveLifecycle.CloseBlockedMessage;
    }

    private bool CanSave()
    {
        return TryEvaluateSaveReadiness(out _);
    }

    private static bool IsUsableStableReading(IndicatorReading reading)
    {
        return reading.IsOnline &&
               reading.HealthStatus == TruckMate.Domain.Enums.IndicatorHealthStatus.Online &&
               reading.IsStable;
    }

    public void LoadPendingTransaction(WeighTransactionDto dto)
    {
        if (dto is null)
            throw new ArgumentNullException(nameof(dto));

        _transactionId = dto.Id;
        _firstWeightPurchaseOrderNumber = string.IsNullOrWhiteSpace(dto.PurchaseOrderNumber)
            ? null
            : dto.PurchaseOrderNumber.Trim();
        _firstWeightBagCount = dto.BagCount;
        _hasPersistedBagLines = dto.BagLines.Count > 0;
        _legacyBagCountRequiresType = !_hasPersistedBagLines && dto.BagCount.GetValueOrDefault() > 0;

        TransactionNumber = dto.TransactionNumber;
        VehicleNumber = dto.VehicleNumber;
        FirstWeight = dto.FirstWeight;
        FirstWeightTime = dto.FirstWeightDateTimeUtc;

        SupplierName = dto.SupplierName;
        MaterialName = dto.MaterialName;
        TransporterName = dto.TransporterName ?? string.Empty;
        DriverName = dto.DriverName ?? string.Empty;
        JobNo = dto.JobNo ?? string.Empty;
        PurchaseOrderNumber = _firstWeightPurchaseOrderNumber ?? string.Empty;
        BagLines.Clear();
        foreach (var line in dto.BagLines)
            SubscribeBagLine(new BagLineEntryViewModel(line));
        if (_legacyBagCountRequiresType)
            SubscribeBagLine(new BagLineEntryViewModel(dto.BagCount!.Value));
        AddBagLineCommand.RaiseCanExecuteChanged();
        QualityMode = QualityDeductionMode.None;
        IsPurchaseOrderNumberLocked = WasPurchaseOrderNumberProvidedAtFirstWeight;
        IsBagCountLocked = WasBagCountProvidedAtFirstWeight;
        OnPropertyChanged(nameof(WasPurchaseOrderNumberProvidedAtFirstWeight));
        OnPropertyChanged(nameof(WasBagCountProvidedAtFirstWeight));
        OnPropertyChanged(nameof(CommercialDetailsHint));

        AppendRemarks = string.Empty;
        ManualWeight = null;
        IsManualEntry = false;
        PrintFinalTicket = false;
        CaptureSnapshots = true;
        LoadGatePassDetails(dto);
        SaveStatusMessage = string.Empty;

        var current = _indicatorStateStore.CurrentReading;
        LiveWeight = current.Weight;
        IsWeightStable = IsUsableStableReading(current);
        IndicatorHealthStatus = current.HealthStatus.ToString();
        RefreshSaveState();
    }

    private void CalculateNet()
    {
        var secondWeight = IsManualEntry ? ManualWeight.GetValueOrDefault() : LiveWeight;
        NetWeight = secondWeight > 0m ? Math.Abs(secondWeight - FirstWeight) : 0m;
        RefreshBagSummary();
    }

    private void AddBagLine()
    {
        if (!_legacyBagCountRequiresType)
            SubscribeBagLine(new BagLineEntryViewModel());
    }

    private void SubscribeBagLine(BagLineEntryViewModel line)
    {
        line.PropertyChanged += (_, _) => RefreshSaveState();
        BagLines.Add(line);
        RefreshSaveState();
    }

    private void RemoveBagLine(BagLineEntryViewModel? line)
    {
        if (line is not null && !line.IsCountLocked && BagLines.Remove(line))
            RefreshSaveState();
    }

    private bool TryGetNewBagLines(out IReadOnlyList<BagLineInputDto> inputs)
    {
        var result = new List<BagLineInputDto>();
        foreach (var line in BagLines.Where(x => !x.IsLocked))
        {
            if (!line.TryGetInput(out var input) || input is null)
            {
                inputs = Array.Empty<BagLineInputDto>();
                return false;
            }
            result.Add(input);
        }

        inputs = result;
        return result.Select(x => x.BagId).Distinct().Count() == result.Count &&
               !result.Any(x => BagLines.Any(y => y.IsLocked && y.BagId == x.BagId));
    }

    private bool TryGetQualityValues(out decimal? percentage, out decimal? quantity)
    {
        percentage = null;
        quantity = null;
        if (QualityMode == QualityDeductionMode.None) return true;
        if (QualityMode == QualityDeductionMode.Percentage)
        {
            if (!InputDecimalParser.TryParse(QualityPercentageText, out var parsed) || parsed <= 0m || parsed > 100m)
                return false;
            percentage = parsed;
            return true;
        }
        if (QualityMode == QualityDeductionMode.QuantityKilograms)
        {
            if (!InputDecimalParser.TryParse(QualityQuantityText, out var parsed) || parsed <= 0m)
                return false;
            quantity = parsed;
            return true;
        }
        return false;
    }

    private bool TryCalculatePreview(out WeighingDeductionResult? calculation)
    {
        calculation = null;
        if (!TryGetNewBagLines(out _) || !TryGetQualityValues(out var percentage, out var quantity))
            return false;
        try
        {
            var weight = IsManualEntry ? ManualWeight.GetValueOrDefault() : LiveWeight;
            if (weight <= 0m)
                return false;
            calculation = WeighingDeductionCalculator.Calculate(
                Math.Abs(weight - FirstWeight), BagLines.Select(x => x.DeductionKilograms),
                QualityMode, percentage, quantity);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private void RefreshBagSummary()
    {
        OnPropertyChanged(nameof(BagDeductionPreview));
        OnPropertyChanged(nameof(NetAfterBagPreview));
        OnPropertyChanged(nameof(QualityDeductionPreview));
        OnPropertyChanged(nameof(FinalNetPreview));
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

        try
        {
            IsBusy = true;
            IsSaving = true;
            SaveStatusMessage = string.Empty;
            token.ThrowIfCancellationRequested();

            if (!TryResolveCommercialDetails(out var poNumber, out var bagCount, out var validationError))
            {
                SaveStatusMessage = validationError ?? "PO Number and Bag Types are required.";
                if (!IsDisposed)
                    _dialogService.ShowError(SaveStatusMessage);
                return;
            }

            if (!TryGetNewBagLines(out var newBagLines) ||
                !TryGetQualityValues(out var qualityPercentage, out var qualityQuantity) ||
                !TryCalculatePreview(out _))
            {
                SaveStatusMessage = "Review Bag Types and Quality Deduction before final save.";
                _dialogService.ShowError(SaveStatusMessage);
                return;
            }

            if (poNumber is not null && poNumber.Length > 100)
            {
                SaveStatusMessage = "PO Number cannot exceed 100 characters.";
                if (!IsDisposed)
                    _dialogService.ShowError(SaveStatusMessage);
                return;
            }

            var result = await _transactionService.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
            {
                TransactionId = _transactionId,
                TransactionNumber = TransactionNumber,
                VehicleNumber = VehicleNumber,
                AppendRemarks = AppendRemarks,
                ManualWeight = ManualWeight,
                IsManualEntry = IsManualEntry,
                PurchaseOrderNumber = poNumber,
                BagCount = bagCount,
                BagLines = newBagLines,
                QualityDeductionMode = QualityMode,
                QualityDeductionPercentage = qualityPercentage,
                QualityDeductionQuantityKilograms = qualityQuantity,
                PrintFinalTicket = PrintFinalTicket,
                CaptureSnapshots = CaptureSnapshots
            }, token);

            if (!result.IsSuccess)
            {
                SaveStatusMessage = result.Error ?? "Unable to save second weight.";
                if (!IsDisposed)
                    _dialogService.ShowError(SaveStatusMessage);
                return;
            }

            // Committed: Save Final can never run again for this window, whatever happens to the UI steps below.
            _saveLifecycle.MarkCompleted();

            if (result.Value is not null)
            {
                LiveWeight = result.Value.SecondWeight ?? LiveWeight;
                NetWeight = result.Value.NetWeight ?? NetWeight;
                PurchaseOrderNumber = result.Value.PurchaseOrderNumber ?? PurchaseOrderNumber;
                IsPurchaseOrderNumberLocked = result.Value.IsPurchaseOrderNumberLocked;
                IsBagCountLocked = result.Value.IsBagCountLocked;
            }

            SaveStatusMessage = result.Warnings.Count > 0
                ? $"Second weight saved successfully. {string.Join(" ", result.Warnings)}"
                : "Second weight saved successfully.";

            if (result.Warnings.Count > 0)
            {
                if (!IsDisposed)
                    _dialogService.ShowWarning(SaveStatusMessage);
            }
            else
            {
                if (!IsDisposed)
                    _dialogService.ShowInfo(SaveStatusMessage);
            }

            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            SaveStatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(
                ex,
                "Second weight save failed",
                nameof(SaveAsync),
                new ExceptionLogContext
                {
                    MethodName = nameof(SaveAsync),
                    TransactionNumber = TransactionNumber,
                    VehicleNumber = VehicleNumber
                }.Add("SecondWeight", LiveWeight)
                 .Add("ManualWeight", ManualWeight)
                 .Add("PrintFinalTicket", PrintFinalTicket)
                 .Add("CaptureSnapshots", CaptureSnapshots));

            SaveStatusMessage = "Could not save the weight. Please check the database connection and try again. The application will remain open.";
            if (!IsDisposed)
                _dialogService.ShowError(SaveStatusMessage);
        }
        finally
        {
            _saveLifecycle.EndAttempt();
            IsSaving = false;
            IsBusy = false;
            _saveLock.Release();
        }
    }

    private Task LoadCameraFeedsAsync() => LoadCameraFeedsAsync(skipIfInitialized: false, DisposalToken);

    private bool TryResolveCommercialDetails(
        out string? purchaseOrderNumber,
        out int? bagCount,
        out string? error)
    {
        purchaseOrderNumber = WasPurchaseOrderNumberProvidedAtFirstWeight
            ? _firstWeightPurchaseOrderNumber
            : string.IsNullOrWhiteSpace(PurchaseOrderNumber)
                ? null
                : PurchaseOrderNumber.Trim();
        bagCount = _hasPersistedBagLines ? null : _firstWeightBagCount;
        error = null;

        // A PO number is an Eco Spices-era requirement; a transaction identified by an ERP Gate Pass does not need one.
        if (purchaseOrderNumber is null && !HasGatePass)
        {
            error = "PO Number is required to complete this transaction.";
            return false;
        }

        if (purchaseOrderNumber is not null && purchaseOrderNumber.Length > 100)
        {
            error = "PO Number cannot exceed 100 characters.";
            return false;
        }

        // Bag Types are optional: no bag line = Bag Deduction 0 kg.
        return true;
    }

    private string GetSaveReadinessMessage()
    {
        TryEvaluateSaveReadiness(out var message);
        return message;
    }

    private bool TryEvaluateSaveReadiness(out string message)
    {
        if (_saveLifecycle.IsCompleted)
        {
            message = "Second weight saved";
            return false;
        }

        if (IsBusy || IsSaving)
        {
            message = "Saving second weight...";
            return false;
        }
        if (_transactionId <= 0 || string.IsNullOrWhiteSpace(VehicleNumber) || string.IsNullOrWhiteSpace(TransactionNumber))
        {
            message = "Waiting for pending transaction details";
            return false;
        }

        if (!TryResolveCommercialDetails(out _, out _, out var validationError))
        {
            message = validationError switch
            {
                "PO Number is required to complete this transaction." => "PO Number required",
                "At least one Bag Type is required to complete this transaction." => "Bag Type required",
                "PO Number and Bag Types are required to complete this transaction." => "PO Number and Bag Type required",
                _ => validationError ?? "Required transaction details are invalid"
            };
            return false;
        }

        if (IsManualEntry)
        {
            if (ManualWeight.GetValueOrDefault() <= 0m)
            {
                message = "Valid manual weight required";
                return false;
            }
        }
        else if (!IsWeightStable)
        {
            message = "Waiting for stable weight";
            return false;
        }
        else if (LiveWeight <= 0m)
        {
            message = "Waiting for valid second weight";
            return false;
        }

        if (!TryGetNewBagLines(out _) || !TryGetQualityValues(out _, out _) ||
            !TryCalculatePreview(out _))
        {
            message = "Review Bag Types and Quality Deduction";
            return false;
        }

        message = "Ready to save";
        return true;
    }

    private void RefreshSaveState()
    {
        RefreshBagSummary();
        SaveCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(IsReadyToSave));
        OnPropertyChanged(nameof(SaveReadinessMessage));
        OnPropertyChanged(nameof(DisplayStatusMessage));
    }

    private void ClearSaveStatusAfterUserEdit()
    {
        if (!IsBusy && !IsSaving && !string.IsNullOrEmpty(SaveStatusMessage))
            SaveStatusMessage = string.Empty;
    }

    private async Task LoadCameraFeedsAsync(bool skipIfInitialized, CancellationToken cancellationToken = default)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
        var token = linkedCts.Token;

        await _initializeLock.WaitAsync(token);
        try
        {
            if (skipIfInitialized && _isInitialized)
                return;

            token.ThrowIfCancellationRequested();
            CameraFeeds.Clear();

            var cctvEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.Cctv);
            if (!cctvEnabled)
            {
                IsCameraSectionVisible = false;
                _isInitialized = true;
                return;
            }

            var cameras = await _transactionService.GetActiveCamerasAsync(token);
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
            _isInitialized = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Second weight camera load failed", nameof(LoadCameraFeedsAsync));
            IsCameraSectionVisible = false;
            SaveStatusMessage = $"Failed to load cameras: {ex.Message}";
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        SaveCommand.Cancel();
        base.Dispose();
        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;
    }

    private async Task LogExceptionAsync(
        Exception exception,
        string title,
        string source,
        ExceptionLogContext? context = null)
    {
        await LogSafelyAsync(_exceptionLogger, exception, title, source, context);
    }
}





//using System;
//using System.Collections.ObjectModel;
//using System.Linq;
//using System.Threading;
//using System.Threading.Tasks;
//using TruckMate.Application.Abstractions.Hardware;
//using TruckMate.Application.Abstractions.System;
//using TruckMate.Application.Common;
//using TruckMate.Application.DTOs.Mobile;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Features.Settings.Services;
//using TruckMate.Application.Features.Transactions.Commands;
//using TruckMate.Application.Features.Transactions.Services;
//using TruckMate.Application.Hardware.Models;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;
//using TruckMate.Presentation.Wpf.Services;

//namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

//public sealed class SecondWeightViewModel : ViewModelBase, IDisposable
//{
//    private readonly TransactionApplicationService _transactionService;
//    private readonly DialogService _dialogService;
//    private readonly SystemSettingsManagementService _settingsService;
//    private readonly IIndicatorStateStore _indicatorStateStore;
//    private readonly IExceptionLogger _exceptionLogger;
//    private readonly SemaphoreSlim _initializeLock = new(1, 1);
//    private readonly SemaphoreSlim _saveLock = new(1, 1);
//    private readonly EventHandler<IndicatorReading> _readingChangedHandler;

//    private string _transactionNumber = string.Empty;
//    private string _vehicleNumber = string.Empty;
//    private string _supplierName = string.Empty;
//    private string _materialName = string.Empty;
//    private string _transporterName = string.Empty;
//    private string _driverName = string.Empty;
//    private string? _appendRemarks;
//    private decimal? _manualWeight;
//    private bool _isManualEntry;
//    private bool _printFinalTicket = true;
//    private bool _captureSnapshots = true;
//    private bool _isBusy;
//    private decimal _firstWeight;
//    private DateTime _firstWeightTime;
//    private decimal _liveWeight;
//    private decimal _netWeight;
//    private string _saveStatusMessage = string.Empty;
//    private bool _isCameraSectionVisible = true;
//    private bool _isInitialized;
//    private bool _isWeightStable;
//    private string _indicatorHealthStatus = TruckMate.Domain.Enums.IndicatorHealthStatus.Offline.ToString();

//    public SecondWeightViewModel(
//        TransactionApplicationService transactionService,
//        SystemSettingsManagementService settingsService,
//        DialogService dialogService,
//        IIndicatorStateStore indicatorStateStore,
//        IExceptionLogger exceptionLogger)
//    {
//        _transactionService = transactionService;
//        _dialogService = dialogService;
//        _settingsService = settingsService;
//        _indicatorStateStore = indicatorStateStore;
//        _exceptionLogger = exceptionLogger;

//        SaveCommand = new AsyncRelayCommand(SaveAsync, CanSave);

//        var current = _indicatorStateStore.CurrentReading;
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

//                LiveWeight = reading.Weight;
//                IsWeightStable = IsUsableStableReading(reading);
//                IndicatorHealthStatus = reading.HealthStatus.ToString();
//            }));
//        };
//        _indicatorStateStore.ReadingChanged += _readingChangedHandler;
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

//    public string TransactionNumber
//    {
//        get => _transactionNumber;
//        set => SetProperty(ref _transactionNumber, value);
//    }

//    public string VehicleNumber
//    {
//        get => _vehicleNumber;
//        set => SetProperty(ref _vehicleNumber, value);
//    }

//    public string SupplierName
//    {
//        get => _supplierName;
//        set => SetProperty(ref _supplierName, value);
//    }

//    public string MaterialName
//    {
//        get => _materialName;
//        set => SetProperty(ref _materialName, value);
//    }

//    public string TransporterName
//    {
//        get => _transporterName;
//        set => SetProperty(ref _transporterName, value);
//    }

//    public string DriverName
//    {
//        get => _driverName;
//        set => SetProperty(ref _driverName, value);
//    }

//    public decimal FirstWeight
//    {
//        get => _firstWeight;
//        set
//        {
//            if (SetProperty(ref _firstWeight, value))
//            {
//                CalculateNet();
//            }
//        }
//    }

//    public DateTime FirstWeightTime
//    {
//        get => _firstWeightTime;
//        set => SetProperty(ref _firstWeightTime, value);
//    }

//    public decimal LiveWeight
//    {
//        get => _liveWeight;
//        set
//        {
//            if (SetProperty(ref _liveWeight, value))
//            {
//                CalculateNet();
//            }
//        }
//    }

//    public decimal NetWeight
//    {
//        get => _netWeight;
//        private set => SetProperty(ref _netWeight, value);
//    }

//    public string? AppendRemarks
//    {
//        get => _appendRemarks;
//        set => SetProperty(ref _appendRemarks, value);
//    }

//    public decimal? ManualWeight
//    {
//        get => _manualWeight;
//        set => SetProperty(ref _manualWeight, value);
//    }

//    public bool IsManualEntry
//    {
//        get => _isManualEntry;
//        set => SetProperty(ref _isManualEntry, value);
//    }

//    public bool PrintFinalTicket
//    {
//        get => _printFinalTicket;
//        set => SetProperty(ref _printFinalTicket, value);
//    }

//    public bool CaptureSnapshots
//    {
//        get => _captureSnapshots;
//        set => SetProperty(ref _captureSnapshots, value);
//    }

//    public bool IsBusy
//    {
//        get => _isBusy;
//        set
//        {
//            if (SetProperty(ref _isBusy, value))
//            {
//                SaveCommand.RaiseCanExecuteChanged();
//            }
//        }
//    }

//    public string SaveStatusMessage
//    {
//        get => _saveStatusMessage;
//        set => SetProperty(ref _saveStatusMessage, value);
//    }

//    public bool IsCameraSectionVisible
//    {
//        get => _isCameraSectionVisible;
//        set => SetProperty(ref _isCameraSectionVisible, value);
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

//    public ObservableCollection<CameraFeedItem> CameraFeeds { get; } = new();

//    public AsyncRelayCommand SaveCommand { get; }

//    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
//        LoadCameraFeedsAsync(skipIfInitialized: true, cancellationToken);

//    private bool CanSave()
//    {
//        return !IsBusy
//               && !string.IsNullOrWhiteSpace(VehicleNumber)
//               && !string.IsNullOrWhiteSpace(TransactionNumber);
//    }

//    private static bool IsUsableStableReading(IndicatorReading reading)
//    {
//        return reading.IsOnline &&
//               reading.HealthStatus == TruckMate.Domain.Enums.IndicatorHealthStatus.Online &&
//               reading.IsStable;
//    }

//    public void LoadPendingTransaction(WeighTransactionDto dto)
//    {
//        if (dto is null)
//            throw new ArgumentNullException(nameof(dto));

//        TransactionNumber = dto.TransactionNumber;
//        VehicleNumber = dto.VehicleNumber;
//        FirstWeight = dto.FirstWeight;
//        FirstWeightTime = dto.FirstWeightDateTimeUtc;

//        SupplierName = dto.SupplierName;
//        MaterialName = dto.MaterialName;
//        TransporterName = dto.TransporterName ?? string.Empty;
//        DriverName = dto.DriverName ?? string.Empty;

//        AppendRemarks = string.Empty;
//        ManualWeight = null;
//        IsManualEntry = false;
//        PrintFinalTicket = true;
//        CaptureSnapshots = true;
//        SaveStatusMessage = string.Empty;

//        LiveWeight = 0m;
//        NetWeight = 0m;
//    }

//    private void CalculateNet()
//    {
//        NetWeight = Math.Abs(LiveWeight - FirstWeight);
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
//            SaveStatusMessage = string.Empty;
//            token.ThrowIfCancellationRequested();

//            var result = await _transactionService.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
//            {
//                VehicleNumber = VehicleNumber,
//                AppendRemarks = AppendRemarks,
//                ManualWeight = ManualWeight,
//                IsManualEntry = IsManualEntry,
//                PrintFinalTicket = PrintFinalTicket,
//                CaptureSnapshots = CaptureSnapshots
//            }, token);

//            if (!result.IsSuccess)
//            {
//                SaveStatusMessage = result.Error ?? "Unable to save second weight.";
//                if (!IsDisposed)
//                    _dialogService.ShowError(SaveStatusMessage);
//                return;
//            }

//            if (result.Value is not null)
//            {
//                LiveWeight = result.Value.SecondWeight ?? LiveWeight;
//                NetWeight = result.Value.NetWeight ?? NetWeight;
//            }



//            SaveStatusMessage = result.Warnings.Count > 0
//                ? $"Second weight saved successfully. {string.Join(" ", result.Warnings)}"
//                : "Second weight saved successfully.";

//            if (result.Warnings.Count > 0)
//            {
//                if (!IsDisposed)
//                    _dialogService.ShowWarning(SaveStatusMessage);
//            }
//            else
//            {
//                if (!IsDisposed)
//                    _dialogService.ShowInfo(SaveStatusMessage);
//            }
//        }
//        catch (OperationCanceledException)
//        {
//            SaveStatusMessage = string.Empty;
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(
//                ex,
//                "Second weight save failed",
//                nameof(SaveAsync),
//                new ExceptionLogContext
//                {
//                    MethodName = nameof(SaveAsync),
//                    TransactionNumber = TransactionNumber,
//                    VehicleNumber = VehicleNumber
//            });
//            SaveStatusMessage = "Second weight save failed. The error was logged.";
//            if (!IsDisposed)
//                _dialogService.ShowError(SaveStatusMessage);
//        }
//        finally
//        {
//            IsBusy = false;
//            _saveLock.Release();
//        }
//    }

//    private Task LoadCameraFeedsAsync() => LoadCameraFeedsAsync(skipIfInitialized: false, DisposalToken);

//    private async Task LoadCameraFeedsAsync(bool skipIfInitialized, CancellationToken cancellationToken = default)
//    {
//        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
//        var token = linkedCts.Token;

//        await _initializeLock.WaitAsync(token);
//        try
//        {
//            if (skipIfInitialized && _isInitialized)
//                return;

//            token.ThrowIfCancellationRequested();
//            CameraFeeds.Clear();

//            var cctvEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.Cctv);
//            if (!cctvEnabled)
//            {
//                IsCameraSectionVisible = false;
//                _isInitialized = true;
//                return;
//            }

//            var cameras = await _transactionService.GetActiveCamerasAsync(token);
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
//            _isInitialized = true;
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogExceptionAsync(ex, "Second weight camera load failed", nameof(LoadCameraFeedsAsync));
//            IsCameraSectionVisible = false;
//            SaveStatusMessage = $"Failed to load cameras: {ex.Message}";
//        }
//        finally
//        {
//            _initializeLock.Release();
//        }
//    }

//    public override void Dispose()
//    {
//        if (IsDisposed)
//            return;

//        SaveCommand.Cancel();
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
