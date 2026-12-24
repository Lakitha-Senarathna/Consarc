using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

/// <summary>
/// ERP Gate Pass part of the First Weight screen. When the integration is on, a First Weight can only be saved with a
/// Gate Pass the server verified for exactly this vehicle; a vehicle change throws the verification away. The lookup runs
/// in the background (never on the UI thread) and a stale answer for an earlier vehicle is ignored.
/// </summary>
public sealed partial class FirstWeightViewModel
{
    private readonly GatePassLookupService _gatePassLookup;
    private readonly GatePassSettingsService _gatePassSettings;

    private bool _isGatePassMode;
    private GatePassVerification? _verification;
    private bool _isLookupRunning;
    private string _gatePassStatus = string.Empty;
    private string _gatePassStatusKind = "Info";
    private GatePassCandidate? _selectedGatePassCandidate;
    private int _lookupSequence;
    private bool _supplierFromErp;
    private bool _materialFromErp;
    private bool _driverFromErp;

    public AsyncRelayCommand LookupGatePassCommand { get; }
    public AsyncRelayCommand ChooseGatePassCommand { get; }
    public ObservableCollection<GatePassCandidate> GatePassCandidates { get; } = new();

    /// <summary>True when the ERP Gate Pass integration is enabled: a verified Gate Pass is then mandatory.</summary>
    public bool IsGatePassMode
    {
        get => _isGatePassMode;
        private set
        {
            if (SetProperty(ref _isGatePassMode, value))
            {
                OnPropertyChanged(nameof(IsDirectionEditable));
                OnPropertyChanged(nameof(IsVehicleLocked));
                OnPropertyChanged(nameof(ShowErpOffNote));
                RefreshGatePassState();
            }
        }
    }

    public bool IsGatePassVerified => _verification is not null;

    public string GatePassNumber => _verification?.GatePassNumber ?? string.Empty;

    public string ErpRecordNumber => _verification?.ErpRecordNumber ?? string.Empty;

    public string ErpFlowText
    {
        get
        {
            if (_verification is null)
                return string.Empty;

            var flow = string.IsNullOrWhiteSpace(_verification.OperationCode)
                ? _verification.ErpFlow
                : $"{_verification.ErpFlow} / {_verification.OperationCode}";
            return string.IsNullOrWhiteSpace(_verification.TransferNumber)
                ? flow ?? string.Empty
                : $"{flow} · transfer {_verification.TransferNumber}";
        }
    }

    public string GatePassStatus
    {
        get => _gatePassStatus;
        private set => SetProperty(ref _gatePassStatus, value);
    }

    /// <summary>"Ok", "Warning", "Error" or "Info": drives the colour of the ERP status line.</summary>
    public string GatePassStatusKind
    {
        get => _gatePassStatusKind;
        private set => SetProperty(ref _gatePassStatusKind, value);
    }

    public bool IsLookupRunning
    {
        get => _isLookupRunning;
        private set
        {
            if (SetProperty(ref _isLookupRunning, value))
                RefreshGatePassState();
        }
    }

    public bool HasGatePassCandidates => GatePassCandidates.Count > 0;

    public GatePassCandidate? SelectedGatePassCandidate
    {
        get => _selectedGatePassCandidate;
        set
        {
            if (SetProperty(ref _selectedGatePassCandidate, value))
                ChooseGatePassCommand.RaiseCanExecuteChanged();
        }
    }

    // The IN/OUT mode, supplier, material and driver come from the ERP when it provides them and then cannot be edited here.
    public bool IsDirectionEditable => !_isGatePassMode;

    /// <summary>The plate is fixed on this screen unless the Gate Pass integration is on (then it can be corrected and re-verified).</summary>
    public bool IsVehicleLocked => !_isGatePassMode;

    /// <summary>True when the ERP Gate Pass integration is off: the screen says so plainly.</summary>
    public bool ShowErpOffNote => !_isGatePassMode;
    public bool IsSupplierEditable => !_supplierFromErp;
    public bool IsMaterialEditable => !_materialFromErp;
    public bool IsDriverEditable => !_driverFromErp;

    private bool IsGatePassRequirementMet => !_isGatePassMode || _verification is not null;

    private string GatePassSaveBlockedMessage => IsLookupRunning
        ? "Checking the ERP for the Gate Pass. Please wait."
        : "A verified ERP Gate Pass is required. Search for the Gate Pass of this vehicle first.";

    private bool CanLookupGatePass() => _isGatePassMode && !_isLookupRunning && !IsDisposed;

    private bool CanChooseGatePass() =>
        _isGatePassMode && !_isLookupRunning && SelectedGatePassCandidate is { IsUsable: true };

    /// <summary>Resets the Gate Pass state for a (new) vehicle and starts the single automatic lookup when the integration is on.</summary>
    private async Task PrepareGatePassForVehicleAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _lookupSequence);
        ClearVerification(clearFields: true);
        GatePassCandidates.Clear();
        SelectedGatePassCandidate = null;
        OnPropertyChanged(nameof(HasGatePassCandidates));

        GatePassModeInfo mode;
        try
        {
            mode = await _gatePassSettings.GetModeAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Without knowing the mode the First Weight must not silently skip the Gate Pass: treat it as required.
            await LogGatePassIssueAsync(ex, "Gate Pass mode could not be read");
            IsGatePassMode = true;
            SetGatePassStatus("The ERP settings could not be read. Search for the Gate Pass again.", "Error");
            return;
        }

        IsGatePassMode = mode.IsEnabled;
        if (!mode.IsEnabled)
        {
            SetGatePassStatus(string.Empty, "Info");
            return;
        }

        if (!mode.IsConfigured)
        {
            SetGatePassStatus(
                (mode.ConfigurationProblem ?? "The ERP connection is not configured.") +
                " First Weight cannot be saved until a Super Admin fixes it.",
                "Error");
            return;
        }

        SetGatePassStatus("Checking the ERP for this vehicle's Gate Pass…", "Info");
        _ = RunLookupAsync(chosen: null, DisposalToken);
    }

    private Task LookupGatePassAsync(CancellationToken cancellationToken) =>
        RunLookupAsync(chosen: null, cancellationToken);

    private Task ChooseGatePassAsync(CancellationToken cancellationToken) =>
        RunLookupAsync(SelectedGatePassCandidate, cancellationToken);

    private async Task RunLookupAsync(GatePassCandidate? chosen, CancellationToken cancellationToken)
    {
        if (!_isGatePassMode || _isLookupRunning || IsDisposed)
            return;

        var vehicle = VehicleNumber;
        var sequence = Interlocked.Increment(ref _lookupSequence);
        IsLookupRunning = true;
        SetGatePassStatus("Checking the ERP for this vehicle's Gate Pass…", "Info");

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, DisposalToken);
            var outcome = chosen is null
                ? await _gatePassLookup.LookupAsync(vehicle, linked.Token)
                : await _gatePassLookup.ChooseAsync(vehicle, chosen, linked.Token);

            // The vehicle (or the window) changed while the ERP was answering: this answer is not for the current vehicle.
            if (IsDisposed || sequence != Volatile.Read(ref _lookupSequence) ||
                !string.Equals(vehicle, VehicleNumber, StringComparison.Ordinal))
                return;

            ApplyOutcome(outcome);
        }
        catch (OperationCanceledException)
        {
            // Window closed or lookup cancelled: nothing to show.
        }
        catch (Exception ex)
        {
            await LogGatePassIssueAsync(ex, "Gate Pass lookup failed");
            if (!IsDisposed)
            {
                ClearVerification(clearFields: true);
                SetGatePassStatus("The Gate Pass lookup failed unexpectedly. Search again; First Weight cannot be saved until it is verified.", "Error");
            }
        }
        finally
        {
            if (!IsDisposed)
                IsLookupRunning = false;
        }
    }

    private void ApplyOutcome(GatePassLookupOutcome outcome)
    {
        GatePassCandidates.Clear();
        SelectedGatePassCandidate = null;

        switch (outcome.Status)
        {
            case GatePassLookupStatus.Verified when outcome.Verification is not null:
                ApplyVerification(outcome.Verification);
                SetGatePassStatus(outcome.Message, "Ok");
                break;

            case GatePassLookupStatus.NeedsSelection:
                ClearVerification(clearFields: true);
                foreach (var candidate in outcome.Candidates.Where(x => x.IsUsable))
                    GatePassCandidates.Add(candidate);
                SetGatePassStatus(outcome.Message, "Warning");
                break;

            case GatePassLookupStatus.NotRequired:
                ClearVerification(clearFields: true);
                IsGatePassMode = false;
                SetGatePassStatus(string.Empty, "Info");
                break;

            default:
                ClearVerification(clearFields: true);
                SetGatePassStatus(outcome.Message, "Error");
                break;
        }

        OnPropertyChanged(nameof(HasGatePassCandidates));
    }

    private void ApplyVerification(GatePassVerification verification)
    {
        _verification = verification;

        // Direction comes from the configured ERP flow mapping and is read-only while a Gate Pass is attached.
        SetDirection(verification.Direction);

        _driverFromErp = !string.IsNullOrWhiteSpace(verification.DriverName);
        if (_driverFromErp)
            DriverName = verification.DriverName!.Trim();

        _supplierFromErp = !string.IsNullOrWhiteSpace(verification.SupplierName);
        if (_supplierFromErp)
            SetLookupTextFromErp(verification.SupplierName!.Trim(), isSupplier: true);

        _materialFromErp = !string.IsNullOrWhiteSpace(verification.Material);
        if (_materialFromErp)
            SetLookupTextFromErp(verification.Material!.Trim(), isSupplier: false);

        RefreshGatePassState();
    }

    private void SetLookupTextFromErp(string text, bool isSupplier)
    {
        // Fill the box without opening its drop-down or running the type-ahead filter.
        if (isSupplier)
        {
            _isProgrammaticSupplierSelection = true;
            try
            {
                SupplierText = text;
            }
            finally
            {
                _isProgrammaticSupplierSelection = false;
            }

            IsSupplierDropDownOpen = false;
        }
        else
        {
            _isProgrammaticMaterialSelection = true;
            try
            {
                MaterialText = text;
            }
            finally
            {
                _isProgrammaticMaterialSelection = false;
            }

            IsMaterialDropDownOpen = false;
        }
    }

    /// <summary>
    /// Drops the verified Gate Pass. With <paramref name="clearFields"/> the values that came from it (driver, supplier,
    /// material) are cleared too, so nothing from another vehicle's Gate Pass stays on screen.
    /// </summary>
    private void ClearVerification(bool clearFields)
    {
        var hadVerification = _verification is not null;
        _verification = null;

        if (clearFields)
        {
            if (_driverFromErp)
                DriverName = string.Empty;
            if (_supplierFromErp)
                SetLookupTextFromErp(string.Empty, isSupplier: true);
            if (_materialFromErp)
                SetLookupTextFromErp(string.Empty, isSupplier: false);
        }

        _driverFromErp = false;
        _supplierFromErp = false;
        _materialFromErp = false;

        if (hadVerification || clearFields)
            RefreshGatePassState();
    }

    private void OnVehicleNumberChangedForGatePass()
    {
        if (_verification is null && !_isLookupRunning)
            return;

        // The vehicle changed after a lookup: the old verification no longer belongs to it, and an answer still on its
        // way for the old vehicle must be ignored. A new lookup is run only when the operator asks (never per keystroke).
        Interlocked.Increment(ref _lookupSequence);
        GatePassCandidates.Clear();
        SelectedGatePassCandidate = null;
        ClearVerification(clearFields: true);
        OnPropertyChanged(nameof(HasGatePassCandidates));
        if (_isGatePassMode)
            SetGatePassStatus("The vehicle number changed. Search for the Gate Pass of this vehicle again.", "Warning");
    }

    private void SetGatePassStatus(string text, string kind)
    {
        GatePassStatus = text;
        GatePassStatusKind = kind;
    }

    private void RefreshGatePassState()
    {
        OnPropertyChanged(nameof(IsGatePassVerified));
        OnPropertyChanged(nameof(GatePassNumber));
        OnPropertyChanged(nameof(ErpRecordNumber));
        OnPropertyChanged(nameof(ErpFlowText));
        OnPropertyChanged(nameof(IsSupplierEditable));
        OnPropertyChanged(nameof(IsMaterialEditable));
        OnPropertyChanged(nameof(IsDriverEditable));
        LookupGatePassCommand.RaiseCanExecuteChanged();
        ChooseGatePassCommand.RaiseCanExecuteChanged();
        (SaveCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
    }

    private Task LogGatePassIssueAsync(Exception exception, string title) =>
        LogExceptionAsync(
            exception,
            title,
            nameof(RunLookupAsync),
            new TruckMate.Application.Abstractions.System.ExceptionLogContext
            {
                MethodName = nameof(RunLookupAsync),
                TransactionNumber = TransactionNumber,
                VehicleNumber = VehicleNumber
            });
}
