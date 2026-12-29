using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Anpr;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Hardware.Lights;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Transactions;
using TruckMate.Presentation.Wpf.Views.Transactions;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

public sealed partial class OperationPageViewModel : ViewModelBase, IDisposable
{
    private readonly TransactionApplicationService _transactionService;
    private readonly SystemSettingsManagementService _settingsService;
    private readonly IIndicatorStateStore _indicatorStateStore;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly Func<FirstWeightWindow> _firstWeightWindowFactory;
    private readonly Func<SecondWeightWindow> _secondWeightWindowFactory;

    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly SemaphoreSlim _openSecondWeightLock = new(1, 1);
    private readonly EventHandler<IndicatorReading> _readingChangedHandler;
    private bool _isInitialized;
    private readonly ErpQueueAttentionMonitor _attentionMonitor;

    public OperationPageViewModel(
        TransactionApplicationService transactionService,
        SystemSettingsManagementService settingsService,
        IIndicatorStateStore indicatorStateStore,
        IExceptionLogger exceptionLogger,
        Func<FirstWeightWindow> firstWeightWindowFactory,
        Func<SecondWeightWindow> secondWeightWindowFactory,
        ErpQueueAttentionMonitor attentionMonitor,
        IAnprCameraService anprCameraService,
        ITrafficLightService? trafficLightService = null)
    {
        _attentionMonitor = attentionMonitor ?? throw new ArgumentNullException(nameof(attentionMonitor));
        _transactionService = transactionService ?? throw new ArgumentNullException(nameof(transactionService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _indicatorStateStore = indicatorStateStore ?? throw new ArgumentNullException(nameof(indicatorStateStore));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));
        _firstWeightWindowFactory = firstWeightWindowFactory ?? throw new ArgumentNullException(nameof(firstWeightWindowFactory));
        _secondWeightWindowFactory = secondWeightWindowFactory ?? throw new ArgumentNullException(nameof(secondWeightWindowFactory));

        ProceedCommand = new AsyncRelayCommand(ProceedAsync, CanProceed);

        PrintModes = new ObservableCollection<TicketPrintMode>(Enum.GetValues<TicketPrintMode>());
        SelectedPrintMode = TicketPrintMode.Split;

        var current = _indicatorStateStore.CurrentReading;
        LiveWeight = current.Weight;
        StabilityStatus = GetStabilityStatus(current);

        _readingChangedHandler = (_, reading) =>
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                LiveWeight = reading.Weight;
                StabilityStatus = GetStabilityStatus(reading);
                OnPropertyChanged(nameof(IndicatorStatus));
            }));
        };

        _indicatorStateStore.ReadingChanged += _readingChangedHandler;

        _anprCamera = anprCameraService ?? throw new ArgumentNullException(nameof(anprCameraService));
        UseDetectedNumberCommand = new RelayCommand(UseDetectedNumber);
        _plateDetectedHandler = (_, detection) => OnAnprPlateDetected(detection);
        _anprStatusHandler = (_, status) =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || IsDisposed)
                return;

            dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsDisposed)
                    ApplyAnprStatus(status);
            }));
        };

        ApplyAnprStatus(_anprCamera.Status);
        _anprCamera.PlateDetected += _plateDetectedHandler;
        _anprCamera.StatusChanged += _anprStatusHandler;

        _trafficLightService = trafficLightService ?? DisabledTrafficLightService.Instance;
        SetTrafficLightLeftCommand = new AsyncRelayCommand(
            ct => SendTrafficLightSignalAsync(TrafficLightSignalState.LeftGreen, ct),
            CanSendTrafficLightCommand);
        SetTrafficLightRightCommand = new AsyncRelayCommand(
            ct => SendTrafficLightSignalAsync(TrafficLightSignalState.RightGreen, ct),
            CanSendTrafficLightCommand);
        SetTrafficLightAllRedCommand = new AsyncRelayCommand(
            ct => SendTrafficLightSignalAsync(TrafficLightSignalState.AllRed, ct),
            CanSendTrafficLightCommand);

        _trafficLightStatusHandler = (_, status) =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || IsDisposed)
                return;

            dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsDisposed)
                    ApplyTrafficLightStatus(status);
            }));
        };

        ApplyTrafficLightStatus(_trafficLightService.Status);
        _trafficLightService.StatusChanged += _trafficLightStatusHandler;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => LoadCoreAsync(skipIfInitialized: true);

    public Task LoadAsync() => LoadCoreAsync(skipIfInitialized: false);

    private async Task LoadCoreAsync(bool skipIfInitialized)
    {
        await _loadLock.WaitAsync();
        try
        {
            if (skipIfInitialized && _isInitialized)
                return;

            IsPrintServiceEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.PrintService);
            await RefreshGatePassModeAsync();
            await LoadPendingAsync();
            _isInitialized = true;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private string _vehicleNumber = string.Empty;
    public string VehicleNumber
    {
        get => _vehicleNumber;
        set
        {
            if (SetProperty(ref _vehicleNumber, value))
            {
                ProceedCommand.RaiseCanExecuteChanged();

                // Anything that is not an ANPR fill came from the operator (typing, paste, clear, Use Detected Number).
                if (!_isApplyingAnprValue)
                {
                    _anprCoordinator.OnOperatorEdit(value);
                    RefreshAnprSuggestion();
                }
            }
        }
    }

    // ---- ANPR (optional) -----------------------------------------------------------------------------------------
    // The camera may fill or suggest the vehicle number, but the operator always has the last word.
    // The rules live in AnprVehicleNumberCoordinator (Application layer, unit tested); this class only wires them to the UI.
    private readonly AnprVehicleNumberCoordinator _anprCoordinator = new();
    private readonly IAnprCameraService _anprCamera;
    private readonly EventHandler<AnprPlateDetection> _plateDetectedHandler;
    private readonly EventHandler<AnprServiceStatus> _anprStatusHandler;
    private AnprPlateDetection? _pendingAnprDetection;
    private bool _isApplyingAnprValue;
    private string? _anprSuggestedPlate;
    private bool _isAnprEnabled;
    private string _anprStatusText = string.Empty;
    private string _anprStatusKind = "Idle";

    /// <summary>A plate the camera saw while the operator already owns the field; null when there is none.</summary>
    public string? AnprSuggestedPlate
    {
        get => _anprSuggestedPlate;
        private set
        {
            if (SetProperty(ref _anprSuggestedPlate, value))
            {
                OnPropertyChanged(nameof(HasAnprSuggestion));
                OnPropertyChanged(nameof(AnprSuggestionText));
            }
        }
    }

    public bool HasAnprSuggestion => !string.IsNullOrEmpty(_anprSuggestedPlate);
    public string AnprSuggestionText => $"ANPR Detected: {_anprSuggestedPlate}";

    public bool IsAnprEnabled
    {
        get => _isAnprEnabled;
        private set => SetProperty(ref _isAnprEnabled, value);
    }

    public string AnprStatusText
    {
        get => _anprStatusText;
        private set => SetProperty(ref _anprStatusText, value);
    }

    /// <summary>Idle, Ok, Warning or Error (drives the colour of the small status dot).</summary>
    public string AnprStatusKind
    {
        get => _anprStatusKind;
        private set => SetProperty(ref _anprStatusKind, value);
    }

    public RelayCommand UseDetectedNumberCommand { get; }

    private void OnAnprPlateDetected(AnprPlateDetection detection)
    {
        // Runs on the camera listener thread. Keep only the newest plate and queue at most one UI callback, so a burst of
        // detections can never pile up on the dispatcher. Nothing here blocks or touches a database.
        if (IsDisposed)
            return;

        if (Interlocked.Exchange(ref _pendingAnprDetection, detection) is not null)
            return;

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            Interlocked.Exchange(ref _pendingAnprDetection, null);
            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ApplyPendingAnprPlate));
    }

    private void ApplyPendingAnprPlate()
    {
        var detection = Interlocked.Exchange(ref _pendingAnprDetection, null);
        if (detection is null || IsDisposed)
            return;

        var decision = _anprCoordinator.OnPlateDetected(detection.Plate, VehicleNumber, detection.DetectedAtUtc);
        switch (decision.Action)
        {
            case AnprFieldAction.FillField:
                _isApplyingAnprValue = true;
                try
                {
                    VehicleNumber = decision.Plate;
                }
                finally
                {
                    _isApplyingAnprValue = false;
                }

                RefreshAnprSuggestion();
                break;

            case AnprFieldAction.ShowSuggestion:
                AnprSuggestedPlate = decision.Plate;
                break;
        }
    }

    /// <summary>True while a transaction for this vehicle is still waiting for its second weight.</summary>
    private bool IsVehicleStillPending(string? vehicleNumber)
    {
        var wanted = AnprPlateNormalizer.NormalizeForComparison(vehicleNumber);
        return wanted.Length > 0 && PendingTransactions.Any(t => AnprPlateNormalizer.NormalizeForComparison(t.VehicleNumber) == wanted);
    }

    private void RefreshAnprSuggestion() => AnprSuggestedPlate = _anprCoordinator.Suggestion;

    private void UseDetectedNumber()
    {
        var plate = AnprSuggestedPlate;
        if (string.IsNullOrWhiteSpace(plate))
            return;

        // The operator chose this value, so it goes through the normal setter and counts as a manual edit.
        VehicleNumber = plate;
        RefreshAnprSuggestion();
    }

    /// <summary>A new form begins: forget the manual-edit state so the camera can fill the next vehicle.</summary>
    private void ResetVehicleNumberForNewForm(string? handledVehicleNumber = null)
    {
        _isApplyingAnprValue = true;
        try
        {
            VehicleNumber = string.Empty;
        }
        finally
        {
            _isApplyingAnprValue = false;
        }

        _anprCoordinator.StartNewForm(handledVehicleNumber);
        RefreshAnprSuggestion();
    }

    private void ApplyAnprStatus(AnprServiceStatus status)
    {
        var frontState = status.State;
        var backState = status.BackCamera?.State ?? AnprConnectionState.Disabled;
        var frontEnabled = frontState != AnprConnectionState.Disabled;
        var backEnabled = backState != AnprConnectionState.Disabled;

        IsAnprEnabled = frontEnabled || backEnabled;

        // A duration saved in Settings applies to the very next detection: no restart, no reconnect.
        if (AnprStalePlateProtection.IsValid(status.StalePlateProtectionSeconds))
            _anprCoordinator.StalePlateWindow = TimeSpan.FromSeconds(status.StalePlateProtectionSeconds);

        if (!IsAnprEnabled)
        {
            AnprStatusText = string.Empty;
            AnprStatusKind = "Idle";
            return;
        }

        if (frontEnabled && backEnabled)
        {
            AnprStatusText = $"ANPR Front: {ShortAnprLabel(frontState)}  |  Back: {ShortAnprLabel(backState)}";
            AnprStatusKind = CombineAnprKinds(frontState, backState);
            return;
        }

        var activeState = frontEnabled ? frontState : backState;
        var labelPrefix = frontEnabled ? "ANPR camera" : "ANPR back camera";

        AnprStatusText = activeState switch
        {
            AnprConnectionState.Connected => $"{labelPrefix}: waiting for vehicle",
            AnprConnectionState.Connecting => $"{labelPrefix}: connecting",
            AnprConnectionState.Reconnecting => $"{labelPrefix}: reconnecting (manual entry available)",
            AnprConnectionState.AuthenticationFailed => $"{labelPrefix}: login failed (manual entry available)",
            AnprConnectionState.ConnectionError => $"{labelPrefix}: offline (manual entry available)",
            _ => string.Empty
        };
        AnprStatusKind = StateToKind(activeState);
    }

    private static string ShortAnprLabel(AnprConnectionState state) => state switch
    {
        AnprConnectionState.Connected => "Ready",
        AnprConnectionState.Connecting => "Connecting",
        AnprConnectionState.Reconnecting => "Reconnecting",
        AnprConnectionState.AuthenticationFailed => "Login Failed",
        AnprConnectionState.ConnectionError => "Offline",
        _ => "Disabled"
    };

    private static string StateToKind(AnprConnectionState state) => state switch
    {
        AnprConnectionState.Connected => "Ok",
        AnprConnectionState.Connecting or AnprConnectionState.Reconnecting => "Warning",
        AnprConnectionState.AuthenticationFailed or AnprConnectionState.ConnectionError => "Error",
        _ => "Idle"
    };

    private static string CombineAnprKinds(AnprConnectionState front, AnprConnectionState back)
    {
        var frontKind = StateToKind(front);
        var backKind = StateToKind(back);
        if (frontKind == "Error" || backKind == "Error")
            return "Error";
        if (frontKind == "Warning" || backKind == "Warning")
            return "Warning";
        return frontKind == "Ok" || backKind == "Ok" ? "Ok" : "Idle";
    }

    private async Task ProceedAsync()
    {
        // From PROCEED until the weighing window is closed the camera must not touch the field or offer suggestions,
        // so a late detection can never affect a transaction that is being opened, saved or already saved.
        _anprCoordinator.Lock();
        RefreshAnprSuggestion();
        try
        {
            await ProceedCoreAsync();
        }
        finally
        {
            _anprCoordinator.Unlock();
        }
    }

    private decimal _liveWeight;
    public decimal LiveWeight
    {
        get => _liveWeight;
        set => SetProperty(ref _liveWeight, value);
    }

    private string _stabilityStatus = "Unstable";
    public string StabilityStatus
    {
        get => _stabilityStatus;
        set => SetProperty(ref _stabilityStatus, value);
    }

    private bool _isPrintServiceEnabled;
    public bool IsPrintServiceEnabled
    {
        get => _isPrintServiceEnabled;
        set => SetProperty(ref _isPrintServiceEnabled, value);
    }

    public ObservableCollection<TicketPrintMode> PrintModes { get; }

    private TicketPrintMode _selectedPrintMode;
    public TicketPrintMode SelectedPrintMode
    {
        get => _selectedPrintMode;
        set => SetProperty(ref _selectedPrintMode, value);
    }

    public ObservableCollection<PendingTransactionListItemDto> PendingTransactions { get; } = new();

    public AsyncRelayCommand ProceedCommand { get; }

    private bool CanProceed()
    {
        return !string.IsNullOrWhiteSpace(VehicleNumber);
    }

    private async Task LoadPendingAsync()
    {
        PendingTransactions.Clear();

        var items = await _transactionService.GetPendingTransactionsAsync();
        foreach (var item in items)
            PendingTransactions.Add(item);

        // A just-completed weighing may have queued an ERP outbox row; refresh the Odoo Sync badge.
        _attentionMonitor.NotifyQueueChanged();
    }

    private async Task ProceedCoreAsync()
    {
        var vehicleNumber = VehicleNumber?.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(vehicleNumber))
        {
            MessageBox.Show(
                "Please enter vehicle number.",
                "TruckMate",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var result = await _transactionService.CheckVehicleEntryStateAsync(vehicleNumber);
        if (!result.IsSuccess || result.Value is null)
        {
            MessageBox.Show(
                result.Error ?? "Vehicle entry state could not be checked.",
                "TruckMate",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        var state = result.Value;

        if (!state.IsDeckEmpty)
        {
            MessageBox.Show(
                $"Please ensure weight is zero. Current weight: {state.CurrentWeight:N0} kg",
                "TruckMate",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        // An open (Pending Second Weight) local transaction always wins: continue it. No Gate Pass lookup, no new First Weight.
        if (state.HasPendingTransaction)
        {
            var pendingId = state.PendingTransactionId ?? ChooseOpenTransaction(state.PendingTransactions);
            if (!pendingId.HasValue)
            {
                if (!state.HasSeveralPendingTransactions)
                {
                    MessageBox.Show(
                        "The pending transaction changed. Refresh the list and try again.",
                        "TruckMate",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                return;
            }

            await OpenSecondWeightAsync(pendingId.Value, vehicleNumber);
            return;
        }

        await OpenFirstWeightAsync(vehicleNumber);
    }

    private async Task OpenFirstWeightAsync(string vehicleNumber)
    {
        FirstWeightWindow? window = null;

        try
        {
            window = _firstWeightWindowFactory();
            if (window.DataContext is not FirstWeightViewModel viewModel)
                throw new InvalidOperationException("First Weight view model is unavailable.");

            await viewModel.InitializeForVehicleAsync(vehicleNumber, SelectedPrintMode);
            window.Owner = System.Windows.Application.Current.MainWindow;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowDialog();
        }
        catch (OperationCanceledException)
        {
            window?.Close();
            return;
        }
        catch (Exception ex)
        {
            window?.Close();
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Open first weight failed",
                nameof(OpenFirstWeightAsync),
                new ExceptionLogContext
                {
                    MethodName = nameof(OpenFirstWeightAsync),
                    VehicleNumber = vehicleNumber
                });
            MessageBox.Show(
                "First weight could not be opened. The error was logged and the application will remain open.",
                "TruckMate",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        await LoadPendingAsync();
        ResetVehicleNumberForNewForm(IsVehicleStillPending(vehicleNumber) ? vehicleNumber : null);
    }

    private async Task OpenSecondWeightAsync(long transactionId, string? vehicleNumber = null)
    {
        SecondWeightWindow? window = null;
        try
        {
            window = _secondWeightWindowFactory();
            if (window.DataContext is not SecondWeightViewModel viewModel)
                throw new InvalidOperationException("Second Weight view model is unavailable.");

            var initialized = await viewModel.InitializeForTransactionAsync(transactionId);
            if (!initialized.IsSuccess)
            {
                window.Close();
                MessageBox.Show(
                    initialized.Error ?? "Pending transaction details could not be loaded.",
                    "TruckMate",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                await LoadPendingAsync();
                return;
            }

            window.Owner = System.Windows.Application.Current.MainWindow;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowDialog();

            await LoadPendingAsync();
            ResetVehicleNumberForNewForm(!string.IsNullOrWhiteSpace(vehicleNumber) && !IsVehicleStillPending(vehicleNumber) ? vehicleNumber : null);
        }
        catch (OperationCanceledException)
        {
            window?.Close();
        }
        catch (Exception ex)
        {
            window?.Close();
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Open second weight failed",
                nameof(OpenSecondWeightAsync),
                new ExceptionLogContext { MethodName = nameof(OpenSecondWeightAsync) }
                    .Add("TransactionId", transactionId));
            MessageBox.Show(
                "Second weight could not be opened. The error was logged and the application will remain open.",
                "TruckMate",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    public async Task OpenSecondWeightFromPendingAsync(PendingTransactionListItemDto? pendingTransaction)
    {
        if (!await _openSecondWeightLock.WaitAsync(0))
            return;

        try
        {
            if (pendingTransaction is null)
            {
                MessageBox.Show(
                    "No pending transaction selected.",
                    "TruckMate",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            // Check if the current scale weight is zero (using the same tolerance as the business logic)
            if (Math.Abs(LiveWeight) > 0.5m)
            {
                MessageBox.Show(
                    "Please make sure the scale is zero before opening second weight.",
                    "TruckMate",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _anprCoordinator.Lock();
            RefreshAnprSuggestion();
            try
            {
                await OpenSecondWeightAsync(pendingTransaction.Id, pendingTransaction.VehicleNumber);
            }
            finally
            {
                _anprCoordinator.Unlock();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Open second weight from pending list failed",
                nameof(OpenSecondWeightFromPendingAsync),
                new ExceptionLogContext
                {
                    MethodName = nameof(OpenSecondWeightFromPendingAsync),
                    TransactionNumber = pendingTransaction?.TransactionNumber,
                    VehicleNumber = pendingTransaction?.VehicleNumber
                });

            if (!IsDisposed)
            {
                MessageBox.Show(
                    "Second weight could not be opened. The error was logged and the application will remain open.",
                    "TruckMate",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        finally
        {
            _openSecondWeightLock.Release();
        }
    }

    private readonly ITrafficLightService _trafficLightService;
    private readonly EventHandler<TrafficLightStatus> _trafficLightStatusHandler;
    private string _trafficLightStatus = "Disabled";
    private string _trafficLightStatusKind = "Idle";
    private bool _isTrafficLightEnabled;
    private bool _isTrafficLightLeftGreen;
    private bool _isTrafficLightRightGreen;
    private bool _isTrafficLightAllRed = true;
    private bool _isTrafficLightBusy;
    private string _trafficLightSignalSummary = "Left: RED  |  Right: RED";

    public AsyncRelayCommand SetTrafficLightLeftCommand { get; }
    public AsyncRelayCommand SetTrafficLightRightCommand { get; }
    public AsyncRelayCommand SetTrafficLightAllRedCommand { get; }

    public string BarrierLeftStatus => "Ready";
    public string BarrierRightStatus => "Ready";
    public string TrafficLightStatus
    {
        get => _trafficLightStatus;
        private set => SetProperty(ref _trafficLightStatus, value);
    }

    /// <summary>Idle, Ok, Warning or Error.</summary>
    public string TrafficLightStatusKind
    {
        get => _trafficLightStatusKind;
        private set => SetProperty(ref _trafficLightStatusKind, value);
    }

    public bool IsTrafficLightEnabled
    {
        get => _isTrafficLightEnabled;
        private set
        {
            if (SetProperty(ref _isTrafficLightEnabled, value))
                RaiseTrafficLightCommandsCanExecute();
        }
    }

    public bool IsTrafficLightLeftGreen
    {
        get => _isTrafficLightLeftGreen;
        private set => SetProperty(ref _isTrafficLightLeftGreen, value);
    }

    public bool IsTrafficLightRightGreen
    {
        get => _isTrafficLightRightGreen;
        private set => SetProperty(ref _isTrafficLightRightGreen, value);
    }

    public bool IsTrafficLightAllRed
    {
        get => _isTrafficLightAllRed;
        private set => SetProperty(ref _isTrafficLightAllRed, value);
    }

    public bool IsTrafficLightBusy
    {
        get => _isTrafficLightBusy;
        private set
        {
            if (SetProperty(ref _isTrafficLightBusy, value))
                RaiseTrafficLightCommandsCanExecute();
        }
    }

    public string TrafficLightSignalSummary
    {
        get => _trafficLightSignalSummary;
        private set => SetProperty(ref _trafficLightSignalSummary, value);
    }

    public string CameraStatus => "Ready";
    public string IndicatorStatus => _indicatorStateStore.CurrentConnectionState.HealthStatus.ToString();

    private bool CanSendTrafficLightCommand() => !IsTrafficLightBusy && IsTrafficLightEnabled;

    private void RaiseTrafficLightCommandsCanExecute()
    {
        SetTrafficLightLeftCommand.RaiseCanExecuteChanged();
        SetTrafficLightRightCommand.RaiseCanExecuteChanged();
        SetTrafficLightAllRedCommand.RaiseCanExecuteChanged();
    }

    private async Task SendTrafficLightSignalAsync(TrafficLightSignalState state, CancellationToken cancellationToken)
    {
        if (IsTrafficLightBusy || IsDisposed)
            return;

        try
        {
            IsTrafficLightBusy = true;
            var result = await _trafficLightService.SendSignalAsync(state, cancellationToken);
            ApplyTrafficLightStatus(result.Status);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Traffic light command failed",
                nameof(SendTrafficLightSignalAsync),
                new ExceptionLogContext { MethodName = nameof(SendTrafficLightSignalAsync) }
                    .Add("SignalState", state.ToString()));
        }
        finally
        {
            IsTrafficLightBusy = false;
        }
    }

    private void ApplyTrafficLightStatus(TrafficLightStatus status)
    {
        IsTrafficLightEnabled = status.IsEnabled;

        TrafficLightStatus = status.ConnectionState switch
        {
            TrafficLightConnectionState.Disabled => "Disabled",
            TrafficLightConnectionState.Disconnected => "Disconnected",
            TrafficLightConnectionState.Connecting => "Connecting...",
            TrafficLightConnectionState.Connected => string.IsNullOrWhiteSpace(status.PortName)
                ? "Connected"
                : $"Connected ({status.PortName})",
            TrafficLightConnectionState.ConnectionError => "Error",
            _ => status.ConnectionState.ToString()
        };

        TrafficLightStatusKind = status.ConnectionState switch
        {
            TrafficLightConnectionState.Connected => "Ok",
            TrafficLightConnectionState.Connecting => "Warning",
            TrafficLightConnectionState.ConnectionError => "Error",
            _ => "Idle"
        };

        IsTrafficLightLeftGreen = status.ActiveSignal == TrafficLightSignalState.LeftGreen;
        IsTrafficLightRightGreen = status.ActiveSignal == TrafficLightSignalState.RightGreen;
        IsTrafficLightAllRed = status.ActiveSignal is TrafficLightSignalState.AllRed or TrafficLightSignalState.Unknown;

        TrafficLightSignalSummary = status.ActiveSignal switch
        {
            TrafficLightSignalState.LeftGreen => "Left: GREEN  |  Right: RED",
            TrafficLightSignalState.RightGreen => "Left: RED  |  Right: GREEN",
            _ => "Left: RED  |  Right: RED"
        };
    }

    private sealed class DisabledTrafficLightService : ITrafficLightService
    {
        public static DisabledTrafficLightService Instance { get; } = new();

        public TrafficLightStatus Status => TrafficLightStatus.Initial;
        public event EventHandler<TrafficLightStatus>? StatusChanged { add { } remove { } }
        public IReadOnlyList<string> GetAvailablePorts() => Array.Empty<string>();
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ApplyConfigurationAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TrafficLightCommandResult> ConnectAsync(string portName, int baudRate = TrafficLightSettings.DefaultBaudRate, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrafficLightCommandResult(false, "Traffic light service is unavailable.", Status));
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TrafficLightCommandResult> SendSignalAsync(TrafficLightSignalState state, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrafficLightCommandResult(false, "Traffic light is disabled.", Status));
        public Task SetAllRedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetLeftGreenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetRightGreenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static string GetStabilityStatus(IndicatorReading reading)
    {
        if (!reading.IsOnline || reading.HealthStatus != IndicatorHealthStatus.Online)
            return reading.HealthStatus.ToString();

        return reading.IsStable ? "Stable" : "Unstable";
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        ProceedCommand.Cancel();
        SetTrafficLightLeftCommand.Cancel();
        SetTrafficLightRightCommand.Cancel();
        SetTrafficLightAllRedCommand.Cancel();
        base.Dispose();
        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;
        _anprCamera.PlateDetected -= _plateDetectedHandler;
        _anprCamera.StatusChanged -= _anprStatusHandler;
        _trafficLightService.StatusChanged -= _trafficLightStatusHandler;
    }
}




//using System;
//using System.Collections.ObjectModel;
//using System.Threading;
//using System.Threading.Tasks;
//using TruckMate.Application.Abstractions.Hardware;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Features.Settings.Services;
//using TruckMate.Application.Features.Transactions.Services;
//using TruckMate.Application.Hardware.Models;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;

//namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

//public sealed class OperationPageViewModel : ViewModelBase, IDisposable
//{
//    private readonly TransactionApplicationService _transactionService;
//    private readonly SystemSettingsManagementService _settingsService;
//    private readonly IIndicatorStateStore _indicatorStateStore;
//    private readonly SemaphoreSlim _loadLock = new(1, 1);
//    private readonly EventHandler<IndicatorReading> _readingChangedHandler;
//    private bool _isInitialized;

//    public OperationPageViewModel(
//        TransactionApplicationService transactionService,
//        SystemSettingsManagementService settingsService,
//        IIndicatorStateStore indicatorStateStore)
//    {
//        _transactionService = transactionService;
//        _settingsService = settingsService;
//        _indicatorStateStore = indicatorStateStore;

//        ProceedCommand = new AsyncRelayCommand(ProceedAsync);

//        PrintModes = new ObservableCollection<TicketPrintMode>(Enum.GetValues<TicketPrintMode>());
//        SelectedPrintMode = TicketPrintMode.Split;

//        var current = _indicatorStateStore.CurrentReading;
//        LiveWeight = current.Weight;
//        StabilityStatus = GetStabilityStatus(current);

//        _readingChangedHandler = (_, reading) =>
//        {
//            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
//            {
//                LiveWeight = reading.Weight;
//                StabilityStatus = GetStabilityStatus(reading);
//                OnPropertyChanged(nameof(IndicatorStatus));
//            }));
//        };
//        _indicatorStateStore.ReadingChanged += _readingChangedHandler;
//    }

//    public Task InitializeAsync(CancellationToken cancellationToken = default) => LoadCoreAsync(skipIfInitialized: true);

//    public Task LoadAsync() => LoadCoreAsync(skipIfInitialized: false);

//    private async Task LoadCoreAsync(bool skipIfInitialized)
//    {
//        await _loadLock.WaitAsync();
//        try
//        {
//            if (skipIfInitialized && _isInitialized)
//                return;

//            IsPrintServiceEnabled = await _settingsService.IsFeatureEnabledAsync(FeatureToggleType.PrintService);
//            await LoadPendingAsync();
//            _isInitialized = true;
//        }
//        finally
//        {
//            _loadLock.Release();
//        }
//    }

//    private string _vehicleNumber = string.Empty;
//    public string VehicleNumber
//    {
//        get => _vehicleNumber;
//        set => SetProperty(ref _vehicleNumber, value);
//    }

//    private decimal _liveWeight;
//    public decimal LiveWeight
//    {
//        get => _liveWeight;
//        set => SetProperty(ref _liveWeight, value);
//    }

//    private string _stabilityStatus = "Unstable";
//    public string StabilityStatus
//    {
//        get => _stabilityStatus;
//        set => SetProperty(ref _stabilityStatus, value);
//    }

//    private bool _isPrintServiceEnabled;
//    public bool IsPrintServiceEnabled
//    {
//        get => _isPrintServiceEnabled;
//        set => SetProperty(ref _isPrintServiceEnabled, value);
//    }

//    public ObservableCollection<TicketPrintMode> PrintModes { get; }

//    private TicketPrintMode _selectedPrintMode;
//    public TicketPrintMode SelectedPrintMode
//    {
//        get => _selectedPrintMode;
//        set => SetProperty(ref _selectedPrintMode, value);
//    }

//    public ObservableCollection<PendingTransactionListItemDto> PendingTransactions { get; } = new();

//    public AsyncRelayCommand ProceedCommand { get; }

//    private async Task LoadPendingAsync()
//    {
//        PendingTransactions.Clear();

//        var items = await _transactionService.GetPendingTransactionsAsync();
//        foreach (var item in items)
//            PendingTransactions.Add(item);
//    }

//    private async Task ProceedAsync()
//    {
//        if (string.IsNullOrWhiteSpace(VehicleNumber))
//            return;

//        var result = await _transactionService.CheckVehicleEntryStateAsync(VehicleNumber);
//        if (!result.IsSuccess)
//            return;
//    }

//    public string BarrierLeftStatus => "Ready";
//    public string BarrierRightStatus => "Ready";
//    public string TrafficLightStatus => "Ready";
//    public string CameraStatus => "Ready";
//    public string IndicatorStatus => _indicatorStateStore.CurrentConnectionState.HealthStatus.ToString();

//    private static string GetStabilityStatus(IndicatorReading reading)
//    {
//        if (!reading.IsOnline || reading.HealthStatus != IndicatorHealthStatus.Online)
//            return reading.HealthStatus.ToString();

//        return reading.IsStable ? "Stable" : "Unstable";
//    }

//    public override void Dispose()
//    {
//        if (IsDisposed)
//            return;

//        base.Dispose();
//        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;
//    }
//}
