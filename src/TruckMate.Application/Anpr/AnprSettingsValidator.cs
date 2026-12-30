namespace TruckMate.Application.Anpr;

public sealed class AnprValidationResult
{
    public AnprValidationResult(IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
    {
        Errors = errors;
        Warnings = warnings;
    }

    public IReadOnlyList<string> Errors { get; }
    public IReadOnlyList<string> Warnings { get; }
    public bool IsValid => Errors.Count == 0;

    public string ErrorText => string.Join(" ", Errors);
}

/// <summary>Validates ANPR camera settings and produces friendly, operator-readable messages.</summary>
public static class AnprSettingsValidator
{
    public const int MaxUrlLength = 2048;
    public const int MaxUsernameLength = 128;
    public const int MaxPasswordLength = 256;

    /// <summary>
    /// Validates the settings. When <paramref name="requireComplete"/> is true (enabling, or testing a connection)
    /// Camera API URL, Snapshot URL, user name and password are all required; otherwise only values that were entered
    /// are checked, so a half-finished configuration can be saved while the service stays disabled.
    /// </summary>
    public static AnprValidationResult Validate(AnprCameraSettings settings, bool requireComplete)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var errors = new List<string>();
        var warnings = new List<string>();

        ValidateEndpointInto(settings.FrontEndpoint, requireComplete, prefix: string.Empty, errors, warnings);

        if (settings.BackCamera.HasAnyConfiguration)
        {
            ValidateEndpointInto(
                settings.BackCamera,
                settings.BackCamera.IsEnabled,
                prefix: "Back Camera: ",
                errors,
                warnings);
        }

        ValidateStalePlateProtection(settings.StalePlateProtectionSeconds, errors);

        return new AnprValidationResult(errors, warnings);
    }

    public static AnprValidationResult ValidateEndpoint(
        AnprCameraEndpointSettings endpoint,
        bool requireComplete,
        string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var errors = new List<string>();
        var warnings = new List<string>();
        ValidateEndpointInto(endpoint, requireComplete, prefix, errors, warnings);
        return new AnprValidationResult(errors, warnings);
    }

    private static void ValidateEndpointInto(
        AnprCameraEndpointSettings endpoint,
        bool requireComplete,
        string prefix,
        List<string> errors,
        List<string> warnings)
    {
        ValidateUrl(endpoint, requireComplete, prefix, errors, warnings);
        ValidateSnapshotUrl(endpoint, requireComplete, prefix, errors);
        ValidateCredentials(endpoint, requireComplete, prefix, errors);
    }

    /// <summary>Parses a camera URL; returns null when it is not a usable http/https endpoint.</summary>
    public static Uri? TryParseEndpoint(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > MaxUrlLength)
            return null;

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return null;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return null;

        if (string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            return null;

        return uri;
    }

    private static void ValidateUrl(
        AnprCameraEndpointSettings settings,
        bool requireComplete,
        string prefix,
        List<string> errors,
        List<string> warnings)
    {
        var url = settings.CameraApiUrl;

        if (string.IsNullOrWhiteSpace(url))
        {
            if (requireComplete)
                errors.Add(prefix + "Camera API URL is required.");
            return;
        }

        if (url.Length > MaxUrlLength)
        {
            errors.Add(prefix + $"Camera API URL is too long (maximum {MaxUrlLength} characters).");
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            errors.Add(prefix + "Camera API URL is not a valid address. Example: http://192.168.1.100/ISAPI/Event/notification/alertStream");
            return;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            errors.Add(prefix + "Camera API URL must start with http:// or https://.");
            return;
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            errors.Add(prefix + "Camera API URL must include the camera address.");
            return;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            errors.Add(prefix + "Do not put a user name or password inside the URL. Use the Username and Password fields.");
            return;
        }

        if (uri.AbsolutePath is "/" or "")
            warnings.Add(prefix + "The URL has no path. Hikvision cameras normally use /ISAPI/Event/notification/alertStream.");

        if (settings.AuthenticationMode == AnprAuthenticationMode.Basic && uri.Scheme == Uri.UriSchemeHttp)
            warnings.Add(prefix + "Basic authentication over http:// sends the password unencrypted on the network. Prefer Digest or https://.");
    }

    private static void ValidateSnapshotUrl(AnprCameraEndpointSettings settings, bool requireComplete, string prefix, List<string> errors)
    {
        var url = settings.SnapshotUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            if (requireComplete)
                errors.Add(prefix + "Snapshot URL is required.");
            return;
        }

        if (url.Length > MaxUrlLength)
        {
            errors.Add(prefix + $"Snapshot URL is too long (maximum {MaxUrlLength} characters).");
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            errors.Add(prefix + "Snapshot URL is not a valid http:// or https:// address.");
            return;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
            errors.Add(prefix + "Do not put a user name or password inside the Snapshot URL. Use the Username and Password fields.");
    }

    private static void ValidateCredentials(AnprCameraEndpointSettings settings, bool requireComplete, string prefix, List<string> errors)
    {
        if (requireComplete && string.IsNullOrWhiteSpace(settings.Username))
            errors.Add(prefix + "Username is required.");

        if (settings.Username.Length > MaxUsernameLength)
            errors.Add(prefix + $"Username is too long (maximum {MaxUsernameLength} characters).");

        if (ContainsControlCharacters(settings.Username))
            errors.Add(prefix + "Username contains characters that are not allowed.");

        if (requireComplete && !settings.HasPassword)
            errors.Add(prefix + "Password is required.");

        if (settings.Password is { Length: > MaxPasswordLength })
            errors.Add(prefix + $"Password is too long (maximum {MaxPasswordLength} characters).");

        if (settings.Password is not null && ContainsControlCharacters(settings.Password))
            errors.Add(prefix + "Password contains characters that are not allowed.");
    }

    /// <summary>Validates the stale-plate protection duration on its own (also used by the Admin duration setting).</summary>
    public static string? ValidateStalePlateProtection(int seconds) =>
        AnprStalePlateProtection.IsValid(seconds)
            ? null
            : $"Stale Plate Protection Duration must be between {AnprStalePlateProtection.MinSeconds} and {AnprStalePlateProtection.MaxSeconds} seconds.";

    private static void ValidateStalePlateProtection(int seconds, List<string> errors)
    {
        var error = ValidateStalePlateProtection(seconds);
        if (error is not null)
            errors.Add(error);
    }

    private static bool ContainsControlCharacters(string value)
    {
        foreach (var ch in value)
        {
            if (char.IsControl(ch))
                return true;
        }

        return false;
    }
}
