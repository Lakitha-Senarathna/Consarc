namespace TruckMate.Application.Anpr;

/// <summary>Lifecycle state of the ANPR camera connection, as shown to the operator and administrators.</summary>
public enum AnprConnectionState
{
    Disabled = 0,
    Connecting = 1,
    /// <summary>Stream is open and healthy; no vehicle is currently being reported.</summary>
    Connected = 2,
    Reconnecting = 3,
    AuthenticationFailed = 4,
    ConnectionError = 5
}

/// <summary>HTTP authentication scheme used towards the camera.</summary>
public enum AnprAuthenticationMode
{
    /// <summary>HTTP Digest (default). Never sends the password in clear text.</summary>
    Digest = 0,
    /// <summary>HTTP Basic. Only for devices that cannot do Digest; use HTTPS.</summary>
    Basic = 1
}

/// <summary>
/// A vehicle registration reported by the camera. <see cref="Plate"/> is already trimmed and normalised with the
/// vehicle number rules of the project and is safe to hand to the operator UI.
/// </summary>
public sealed record AnprPlateDetection(
    string Plate,
    string RawPlate,
    int? Confidence,
    DateTime DetectedAtUtc);

/// <summary>Target dimensions for saved ANPR truck snapshots embedded into PDF reports.</summary>
public static class AnprSnapshotDimensions
{
    public const int TargetWidth = 640;
    public const int TargetHeight = 480;
}

/// <summary>Limits of the "Stale Plate Protection Duration" setting.</summary>
public static class AnprStalePlateProtection
{
    public const int DefaultSeconds = 120;
    public const int MinSeconds = 15;
    public const int MaxSeconds = 600;

    public static bool IsValid(int seconds) => seconds is >= MinSeconds and <= MaxSeconds;
}

/// <summary>Immutable status snapshot for a single ANPR camera endpoint.</summary>
public sealed record AnprEndpointStatus
{
    public static AnprEndpointStatus Initial { get; } = new() { State = AnprConnectionState.Disabled };

    public AnprConnectionState State { get; init; }
    public string? LastPlate { get; init; }
    public DateTime? LastDetectedAtUtc { get; init; }
    /// <summary>Last relevant connection error, already sanitised (no URL credentials, no password).</summary>
    public string? LastError { get; init; }
    public DateTime? LastErrorAtUtc { get; init; }
}

/// <summary>Immutable snapshot of the ANPR service state (Front camera + optional independent Back camera). Contains no secrets.</summary>
public sealed record AnprServiceStatus
{
    public static AnprServiceStatus Initial { get; } = new() { State = AnprConnectionState.Disabled };

    public AnprConnectionState State { get; init; }
    public string? LastPlate { get; init; }
    public DateTime? LastDetectedAtUtc { get; init; }
    /// <summary>Last relevant connection error, already sanitised (no URL credentials, no password).</summary>
    public string? LastError { get; init; }
    public DateTime? LastErrorAtUtc { get; init; }

    /// <summary>
    /// The stale-plate protection duration currently in effect. Carried with the status so screens pick up a new value
    /// the moment settings are saved, without a restart.
    /// </summary>
    public int StalePlateProtectionSeconds { get; init; } = AnprStalePlateProtection.DefaultSeconds;

    /// <summary>Live status of Camera 2 (Back ANPR camera).</summary>
    public AnprEndpointStatus BackCamera { get; init; } = AnprEndpointStatus.Initial;
}

/// <summary>Independent settings for a single ANPR camera endpoint.</summary>
public sealed class AnprCameraEndpointSettings
{
    public static AnprCameraEndpointSettings Disabled { get; } =
        new(false, string.Empty, string.Empty, null, AnprAuthenticationMode.Digest);

    public AnprCameraEndpointSettings(
        bool isEnabled,
        string cameraApiUrl,
        string username,
        string? password,
        AnprAuthenticationMode authenticationMode,
        string? snapshotUrl = null)
    {
        IsEnabled = isEnabled;
        CameraApiUrl = (cameraApiUrl ?? string.Empty).Trim();
        Username = (username ?? string.Empty).Trim();
        Password = password;
        AuthenticationMode = authenticationMode;
        SnapshotUrl = (snapshotUrl ?? string.Empty).Trim();
    }

    public bool IsEnabled { get; }
    public string CameraApiUrl { get; }
    public string SnapshotUrl { get; }
    public string Username { get; }
    public string? Password { get; }
    public AnprAuthenticationMode AuthenticationMode { get; }

    public bool HasPassword => !string.IsNullOrEmpty(Password);

    public bool HasAnyConfiguration =>
        IsEnabled
        || !string.IsNullOrWhiteSpace(CameraApiUrl)
        || !string.IsNullOrWhiteSpace(SnapshotUrl)
        || !string.IsNullOrWhiteSpace(Username)
        || HasPassword;

    public bool SameConnectionAs(AnprCameraEndpointSettings other) =>
        IsEnabled == other.IsEnabled
        && AuthenticationMode == other.AuthenticationMode
        && string.Equals(CameraApiUrl, other.CameraApiUrl, StringComparison.Ordinal)
        && string.Equals(SnapshotUrl, other.SnapshotUrl, StringComparison.Ordinal)
        && string.Equals(Username, other.Username, StringComparison.Ordinal)
        && string.Equals(Password ?? string.Empty, other.Password ?? string.Empty, StringComparison.Ordinal);

    public AnprCameraSettings ToSingleCameraSettings(int stalePlateProtectionSeconds = AnprStalePlateProtection.DefaultSeconds) =>
        new(IsEnabled, CameraApiUrl, Username, Password, AuthenticationMode, stalePlateProtectionSeconds, SnapshotUrl);

    public override string ToString() =>
        $"AnprCameraEndpointSettings(Enabled={IsEnabled}, AuthMode={AuthenticationMode}, HasPassword={HasPassword})";
}

/// <summary>
/// ANPR camera settings (Front camera + optional independent Back camera). Passwords are held in memory only;
/// persistence stores them protected. ToString never prints passwords.
/// </summary>
public sealed class AnprCameraSettings
{
    public static AnprCameraSettings Disabled { get; } =
        new(false, string.Empty, string.Empty, null, AnprAuthenticationMode.Digest);

    public AnprCameraSettings(
        bool isEnabled,
        string cameraApiUrl,
        string username,
        string? password,
        AnprAuthenticationMode authenticationMode,
        int stalePlateProtectionSeconds = AnprStalePlateProtection.DefaultSeconds,
        string? snapshotUrl = null,
        AnprCameraEndpointSettings? backCamera = null)
    {
        IsEnabled = isEnabled;
        CameraApiUrl = (cameraApiUrl ?? string.Empty).Trim();
        Username = (username ?? string.Empty).Trim();
        Password = password;
        AuthenticationMode = authenticationMode;
        StalePlateProtectionSeconds = stalePlateProtectionSeconds;
        SnapshotUrl = (snapshotUrl ?? string.Empty).Trim();
        BackCamera = backCamera ?? AnprCameraEndpointSettings.Disabled;
    }

    public bool IsEnabled { get; }
    public string CameraApiUrl { get; }
    public string Username { get; }
    public string? Password { get; }
    public AnprAuthenticationMode AuthenticationMode { get; }

    /// <summary>How long the plate of a just-weighed vehicle is ignored (15 to 600 seconds, default 120).</summary>
    public int StalePlateProtectionSeconds { get; }

    /// <summary>Optional HTTP snapshot URL used when saving weigh transactions.</summary>
    public string SnapshotUrl { get; }

    /// <summary>Independent settings for Camera 2 (Back ANPR camera).</summary>
    public AnprCameraEndpointSettings BackCamera { get; }

    public AnprCameraEndpointSettings FrontEndpoint =>
        new(IsEnabled, CameraApiUrl, Username, Password, AuthenticationMode, SnapshotUrl);

    public bool HasPassword => !string.IsNullOrEmpty(Password);

    public AnprCameraSettings WithPassword(string? password) =>
        new(IsEnabled, CameraApiUrl, Username, password, AuthenticationMode, StalePlateProtectionSeconds, SnapshotUrl, BackCamera);

    public AnprCameraSettings WithEnabled(bool isEnabled) =>
        new(isEnabled, CameraApiUrl, Username, Password, AuthenticationMode, StalePlateProtectionSeconds, SnapshotUrl, BackCamera);

    public AnprCameraSettings WithStalePlateProtectionSeconds(int seconds) =>
        new(IsEnabled, CameraApiUrl, Username, Password, AuthenticationMode, seconds, SnapshotUrl, BackCamera);

    public AnprCameraSettings WithBackCamera(AnprCameraEndpointSettings? backCamera) =>
        new(IsEnabled, CameraApiUrl, Username, Password, AuthenticationMode, StalePlateProtectionSeconds, SnapshotUrl, backCamera);

    /// <summary>True when both settings open the same camera connections (a change of only stale-plate duration needs no reconnect).</summary>
    public bool SameConnectionAs(AnprCameraSettings other) =>
        FrontEndpoint.SameConnectionAs(other.FrontEndpoint)
        && BackCamera.SameConnectionAs(other.BackCamera);

    public override string ToString() =>
        $"AnprCameraSettings(FrontEnabled={IsEnabled}, BackEnabled={BackCamera.IsEnabled}, AuthMode={AuthenticationMode}, HasPassword={HasPassword}, StalePlateProtection={StalePlateProtectionSeconds}s)";
}

public enum AnprTestOutcome
{
    Success = 0,
    InvalidConfiguration = 1,
    Unreachable = 2,
    Timeout = 3,
    AuthenticationFailed = 4,
    EndpointNotFound = 5,
    UnexpectedResponse = 6,
    TlsError = 7,
    Error = 8
}

public sealed record AnprConnectionTestResult(AnprTestOutcome Outcome, string Message)
{
    public bool IsSuccess => Outcome == AnprTestOutcome.Success;
}

/// <summary>Loaded configuration for a single ANPR camera slot. Never carries the password.</summary>
public sealed record AnprEndpointConfigurationDto(
    bool IsEnabled,
    string CameraApiUrl,
    string SnapshotUrl,
    string Username,
    bool HasStoredPassword,
    AnprAuthenticationMode AuthenticationMode,
    string? Problem = null);

/// <summary>Loaded configuration for the settings screen. Never carries passwords.</summary>
public sealed record AnprConfigurationDto(
    bool IsEnabled,
    string CameraApiUrl,
    string Username,
    bool HasStoredPassword,
    AnprAuthenticationMode AuthenticationMode,
    string? Problem,
    int StalePlateProtectionSeconds = AnprStalePlateProtection.DefaultSeconds,
    string SnapshotUrl = "",
    AnprEndpointConfigurationDto? BackCamera = null);

/// <summary>Input for a single ANPR camera slot. A null or empty <see cref="NewPassword"/> keeps the stored password.</summary>
public sealed class AnprEndpointConfigurationRequest
{
    public bool IsEnabled { get; init; }
    public string CameraApiUrl { get; init; } = string.Empty;
    public string SnapshotUrl { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string? NewPassword { get; init; }
    public AnprAuthenticationMode AuthenticationMode { get; init; }
}

/// <summary>Settings screen input. A null or empty <see cref="NewPassword"/> keeps the stored password.</summary>
public sealed class AnprConfigurationRequest
{
    public bool IsEnabled { get; init; }
    public string CameraApiUrl { get; init; } = string.Empty;
    public string SnapshotUrl { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string? NewPassword { get; init; }
    public AnprAuthenticationMode AuthenticationMode { get; init; }
    public int StalePlateProtectionSeconds { get; init; } = AnprStalePlateProtection.DefaultSeconds;
    public AnprEndpointConfigurationRequest? BackCamera { get; init; }

    public override string ToString() =>
        $"AnprConfigurationRequest(FrontEnabled={IsEnabled}, BackEnabled={BackCamera?.IsEnabled ?? false}, AuthMode={AuthenticationMode}, PasswordProvided={!string.IsNullOrEmpty(NewPassword)}, StalePlateProtection={StalePlateProtectionSeconds}s)";
}
