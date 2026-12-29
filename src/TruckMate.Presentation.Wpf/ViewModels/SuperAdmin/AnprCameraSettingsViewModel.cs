using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

/// <summary>
/// ANPR Camera section of the Super Admin settings screen: configuration, Save, Test Connection and live service status.
/// Feedback is shown inline (no pop-ups), and the live status updates from the background service without any blocking.
/// </summary>
public sealed class AnprCameraSettingsViewModel : ViewModelBase
{
    private readonly AnprConfigurationService _service;
    private readonly IAnprCameraService _camera;
    private readonly IAnprEventLog _eventLog;
    private readonly EventHandler<AnprServiceStatus> _statusChangedHandler;

    private bool _isEnabled;
    private string _cameraApiUrl = string.Empty;
    private string _snapshotUrl = string.Empty;
    private string _username = string.Empty;
    private AnprAuthenticationMode _authenticationMode = AnprAuthenticationMode.Digest;
    private string _stalePlateProtectionSecondsText = AnprStalePlateProtection.DefaultSeconds.ToString(CultureInfo.InvariantCulture);
    private string? _newPassword;
    private bool _hasStoredPassword;

    private string _statusText = "Disabled";
    private string _statusKind = "Idle";
    private string _lastDetectedPlateText = "-";
    private string _lastDetectedAtText = "-";
    private string _lastErrorText = "-";

    private string _message = string.Empty;
    private string _messageKind = "Info";
    private bool _isBusy;

    public AnprCameraSettingsViewModel(
        AnprConfigurationService service,
        IAnprCameraService camera,
        IAnprEventLog eventLog)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _eventLog = eventLog ?? throw new ArgumentNullException(nameof(eventLog));

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        TestCommand = new AsyncRelayCommand(TestAsync, () => !IsBusy);
        TestBackCommand = new AsyncRelayCommand(TestBackAsync, () => !IsBusy);

        BackCamera = new AnprSecondaryCameraSettingsViewModel();

        _statusChangedHandler = (_, status) => PostToUi(() => ApplyStatus(status));
        _camera.StatusChanged += _statusChangedHandler;

        ApplyStatus(_camera.Status);
    }

    public Array AuthenticationModes => Enum.GetValues(typeof(AnprAuthenticationMode));

    public AnprSecondaryCameraSettingsViewModel BackCamera { get; }

    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand TestCommand { get; }
    public AsyncRelayCommand TestBackCommand { get; }

    /// <summary>Raised after a save so the view can empty the password box (the value is never kept in the UI).</summary>
    public event Action? PasswordClearRequested;

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public string CameraApiUrl
    {
        get => _cameraApiUrl;
        set => SetProperty(ref _cameraApiUrl, value ?? string.Empty);
    }

    public string SnapshotUrl
    {
        get => _snapshotUrl;
        set => SetProperty(ref _snapshotUrl, value ?? string.Empty);
    }

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value ?? string.Empty);
    }

    public AnprAuthenticationMode AuthenticationMode
    {
        get => _authenticationMode;
        set => SetProperty(ref _authenticationMode, value);
    }

    /// <summary>Stale Plate Protection Duration in seconds, as typed (validated to 15-600 when saved).</summary>
    public string StalePlateProtectionSecondsText
    {
        get => _stalePlateProtectionSecondsText;
        set => SetProperty(ref _stalePlateProtectionSecondsText, value ?? string.Empty);
    }

    public string StalePlateProtectionHint =>
        $"Between {AnprStalePlateProtection.MinSeconds} and {AnprStalePlateProtection.MaxSeconds} seconds (default {AnprStalePlateProtection.DefaultSeconds}). " +
        "A vehicle that was just saved is ignored this long if the camera still sees it. Applies immediately.";

    public bool HasStoredPassword
    {
        get => _hasStoredPassword;
        private set
        {
            if (SetProperty(ref _hasStoredPassword, value))
                OnPropertyChanged(nameof(PasswordHint));
        }
    }

    public string PasswordHint => HasStoredPassword
        ? "A password is saved. Leave blank to keep it, or type a new one."
        : "Enter the camera password.";

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>Idle, Busy, Ok, Warning or Error. The view maps it to a colour.</summary>
    public string StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public string LastDetectedPlateText
    {
        get => _lastDetectedPlateText;
        private set => SetProperty(ref _lastDetectedPlateText, value);
    }

    public string LastDetectedAtText
    {
        get => _lastDetectedAtText;
        private set => SetProperty(ref _lastDetectedAtText, value);
    }

    public string LastErrorText
    {
        get => _lastErrorText;
        private set => SetProperty(ref _lastErrorText, value);
    }

    public string Message
    {
        get => _message;
        private set
        {
            if (SetProperty(ref _message, value))
                OnPropertyChanged(nameof(HasMessage));
        }
    }

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    /// <summary>Info, Success or Error.</summary>
    public string MessageKind
    {
        get => _messageKind;
        private set => SetProperty(ref _messageKind, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SaveCommand.RaiseCanExecuteChanged();
                TestCommand.RaiseCanExecuteChanged();
                TestBackCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Called by the view whenever the password box changes. Kept in memory only until Save/Test.</summary>
    public void SetNewPassword(string? password) => _newPassword = password;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _service.GetConfigurationAsync(cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowMessage(result.Error ?? "ANPR camera settings could not be loaded.", "Error");
                return;
            }

            var config = result.Value;
            IsEnabled = config.IsEnabled;
            CameraApiUrl = config.CameraApiUrl;
            SnapshotUrl = config.SnapshotUrl;
            Username = config.Username;
            AuthenticationMode = config.AuthenticationMode;
            StalePlateProtectionSecondsText = config.StalePlateProtectionSeconds.ToString(CultureInfo.InvariantCulture);
            HasStoredPassword = config.HasStoredPassword;
            BackCamera.LoadFrom(config.BackCamera);

            if (!string.IsNullOrWhiteSpace(config.Problem))
                ShowMessage(config.Problem, "Error");

            ApplyStatus(_camera.Status);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _eventLog.Error("ANPR settings load failed" + " (" + nameof(LoadAsync) + ")", ex);
            ShowMessage("ANPR camera settings could not be loaded. The error was logged.", "Error");
        }
    }

    private AnprConfigurationRequest BuildRequest() => new()
    {
        IsEnabled = IsEnabled,
        CameraApiUrl = CameraApiUrl,
        SnapshotUrl = SnapshotUrl,
        Username = Username,
        NewPassword = _newPassword,
        AuthenticationMode = AuthenticationMode,
        // Not a whole number: -1 is rejected with the same friendly range message as any other out-of-range value.
        StalePlateProtectionSeconds = int.TryParse(StalePlateProtectionSecondsText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : -1,
        BackCamera = BackCamera.BuildRequest()
    };

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ShowMessage(string.Empty, "Info");

            var result = await _service.SaveAsync(BuildRequest(), cancellationToken);
            if (!result.IsSuccess)
            {
                ShowMessage(result.Error ?? "ANPR camera settings could not be saved.", "Error");
                return;
            }

            _newPassword = null;
            PasswordClearRequested?.Invoke();
            BackCamera.ClearNewPassword();

            var anyEnabled = IsEnabled || BackCamera.IsEnabled;
            var text = anyEnabled
                ? "ANPR camera settings saved. Enabled cameras are connecting in the background."
                : "ANPR camera settings saved. All ANPR cameras are disabled; manual vehicle entry is unaffected.";
            if (result.Warnings.Count > 0)
                text += " " + string.Join(" ", result.Warnings);

            ShowMessage(text, result.Warnings.Count > 0 ? "Info" : "Success");

            await LoadAsync(cancellationToken);
            // LoadAsync may have replaced the message with a stored-settings problem; keep the save confirmation visible.
            ShowMessage(text, result.Warnings.Count > 0 ? "Info" : "Success");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _eventLog.Error("ANPR settings save failed" + " (" + nameof(SaveAsync) + ")", ex);
            ShowMessage("ANPR camera settings could not be saved. The error was logged.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task TestAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ShowMessage("Testing the camera connection...", "Info");

            var result = await _service.TestConnectionAsync(BuildRequest(), cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowMessage(result.Error ?? "The connection test failed.", "Error");
                return;
            }

            ShowMessage(result.Value.Message, result.Value.IsSuccess ? "Success" : "Error");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _eventLog.Error("ANPR connection test failed" + " (" + nameof(TestAsync) + ")", ex);
            ShowMessage("The connection test failed unexpectedly. The error was logged.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task TestBackAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ShowMessage("Testing Back Camera connection...", "Info");

            var result = await _service.TestBackConnectionAsync(BuildRequest(), cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowMessage(result.Error ?? "The Back Camera connection test failed.", "Error");
                return;
            }

            ShowMessage("Back Camera: " + result.Value.Message, result.Value.IsSuccess ? "Success" : "Error");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _eventLog.Error("ANPR Back Camera connection test failed" + " (" + nameof(TestBackAsync) + ")", ex);
            ShowMessage("The Back Camera connection test failed unexpectedly. The error was logged.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyStatus(AnprServiceStatus status)
    {
        (StatusText, StatusKind, LastDetectedPlateText, LastDetectedAtText, LastErrorText) =
            FormatEndpointStatus(
                status.State,
                status.LastPlate,
                status.LastDetectedAtUtc,
                status.LastError,
                status.LastErrorAtUtc);

        BackCamera.ApplyStatus(status.BackCamera);
    }

    internal static (string StatusText, string StatusKind, string LastPlate, string LastDetectedAt, string LastError) FormatEndpointStatus(
        AnprConnectionState state,
        string? lastPlate,
        DateTime? lastDetectedAtUtc,
        string? lastError,
        DateTime? lastErrorAtUtc)
    {
        var statusText = state switch
        {
            AnprConnectionState.Disabled => "Disabled",
            AnprConnectionState.Connecting => "Connecting",
            AnprConnectionState.Connected => "Connected - Waiting for Vehicle",
            AnprConnectionState.Reconnecting => "Reconnecting",
            AnprConnectionState.AuthenticationFailed => "Authentication Failed",
            AnprConnectionState.ConnectionError => "Connection Error",
            _ => state.ToString()
        };

        var statusKind = state switch
        {
            AnprConnectionState.Connected => "Ok",
            AnprConnectionState.Connecting or AnprConnectionState.Reconnecting => "Warning",
            AnprConnectionState.AuthenticationFailed or AnprConnectionState.ConnectionError => "Error",
            _ => "Idle"
        };

        var plateText = string.IsNullOrWhiteSpace(lastPlate) ? "-" : lastPlate!;
        var detectedText = lastDetectedAtUtc is { } detectedAt
            ? detectedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            : "-";

        var errorText = string.IsNullOrWhiteSpace(lastError)
            ? "-"
            : lastErrorAtUtc is { } errorAt
                ? $"{errorAt.ToLocalTime():HH:mm:ss}  {lastError}"
                : lastError!;

        return (statusText, statusKind, plateText, detectedText, errorText);
    }

    private void ShowMessage(string text, string kind)
    {
        MessageKind = kind;
        Message = text;
    }

    private static void PostToUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        // Fire-and-forget: the background service never waits for the UI.
        dispatcher.BeginInvoke(action);
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        _camera.StatusChanged -= _statusChangedHandler;
        SaveCommand.Cancel();
        TestCommand.Cancel();
        TestBackCommand.Cancel();
        _newPassword = null;
        BackCamera.Dispose();
        base.Dispose();
    }
}

/// <summary>Independent UI state for Camera 2 (Back ANPR camera) inside <see cref="AnprCameraSettingsViewModel"/>.</summary>
public sealed class AnprSecondaryCameraSettingsViewModel : ViewModelBase
{
    private bool _isEnabled;
    private string _cameraApiUrl = string.Empty;
    private string _snapshotUrl = string.Empty;
    private string _username = string.Empty;
    private AnprAuthenticationMode _authenticationMode = AnprAuthenticationMode.Digest;
    private string? _newPassword;
    private bool _hasStoredPassword;

    private string _statusText = "Disabled";
    private string _statusKind = "Idle";
    private string _lastDetectedPlateText = "-";
    private string _lastDetectedAtText = "-";
    private string _lastErrorText = "-";

    public event Action? PasswordClearRequested;

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public string CameraApiUrl
    {
        get => _cameraApiUrl;
        set => SetProperty(ref _cameraApiUrl, value ?? string.Empty);
    }

    public string SnapshotUrl
    {
        get => _snapshotUrl;
        set => SetProperty(ref _snapshotUrl, value ?? string.Empty);
    }

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value ?? string.Empty);
    }

    public AnprAuthenticationMode AuthenticationMode
    {
        get => _authenticationMode;
        set => SetProperty(ref _authenticationMode, value);
    }

    public bool HasStoredPassword
    {
        get => _hasStoredPassword;
        private set
        {
            if (SetProperty(ref _hasStoredPassword, value))
                OnPropertyChanged(nameof(PasswordHint));
        }
    }

    public string PasswordHint => HasStoredPassword
        ? "A password is saved. Leave blank to keep it, or type a new one."
        : "Enter the camera password.";

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public string LastDetectedPlateText
    {
        get => _lastDetectedPlateText;
        private set => SetProperty(ref _lastDetectedPlateText, value);
    }

    public string LastDetectedAtText
    {
        get => _lastDetectedAtText;
        private set => SetProperty(ref _lastDetectedAtText, value);
    }

    public string LastErrorText
    {
        get => _lastErrorText;
        private set => SetProperty(ref _lastErrorText, value);
    }

    public void SetNewPassword(string? password) => _newPassword = password;

    public void ClearNewPassword()
    {
        _newPassword = null;
        PasswordClearRequested?.Invoke();
    }

    public void LoadFrom(AnprEndpointConfigurationDto? dto)
    {
        if (dto is null)
        {
            IsEnabled = false;
            CameraApiUrl = string.Empty;
            SnapshotUrl = string.Empty;
            Username = string.Empty;
            AuthenticationMode = AnprAuthenticationMode.Digest;
            HasStoredPassword = false;
            return;
        }

        IsEnabled = dto.IsEnabled;
        CameraApiUrl = dto.CameraApiUrl;
        SnapshotUrl = dto.SnapshotUrl;
        Username = dto.Username;
        AuthenticationMode = dto.AuthenticationMode;
        HasStoredPassword = dto.HasStoredPassword;
    }

    public AnprEndpointConfigurationRequest BuildRequest() => new()
    {
        IsEnabled = IsEnabled,
        CameraApiUrl = CameraApiUrl,
        SnapshotUrl = SnapshotUrl,
        Username = Username,
        NewPassword = _newPassword,
        AuthenticationMode = AuthenticationMode
    };

    public void ApplyStatus(AnprEndpointStatus status)
    {
        (StatusText, StatusKind, LastDetectedPlateText, LastDetectedAtText, LastErrorText) =
            AnprCameraSettingsViewModel.FormatEndpointStatus(
                status.State,
                status.LastPlate,
                status.LastDetectedAtUtc,
                status.LastError,
                status.LastErrorAtUtc);
    }

    public override void Dispose()
    {
        _newPassword = null;
        base.Dispose();
    }
}
