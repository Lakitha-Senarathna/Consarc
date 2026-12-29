using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;

namespace TruckMate.Infrastructure.Anpr;

public sealed class AnprSettingsFileOptions
{
    public AnprSettingsFileOptions(string filePath, bool restrictFileAccess = true, string? operatorGroup = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A settings file path is required.", nameof(filePath));

        FilePath = filePath;
        RestrictFileAccess = restrictFileAccess;
        OperatorGroup = string.IsNullOrWhiteSpace(operatorGroup) ? null : operatorGroup.Trim();
    }

    public string FilePath { get; }

    /// <summary>On Windows, restrict the file to SYSTEM, Administrators and the operator group (best effort).</summary>
    public bool RestrictFileAccess { get; }

    /// <summary>
    /// Windows group whose members operate TruckMate on this workstation (for example "TruckMate Operators"). When empty,
    /// the local <c>BUILTIN\Users</c> group is used. When a group IS configured it must resolve to a real, non-broad group:
    /// otherwise saving is refused with a configuration error and access is never widened to the Users group. Access is never
    /// tied to the profile of the user who saved the file.
    /// </summary>
    public string? OperatorGroup { get; }
}

/// <summary>
/// Stores the ANPR settings of this workstation in a small JSON file in the customer-specific TruckMate Config folder under
/// ProgramData (not in a user profile, not in SQL Server).
/// <list type="bullet">
/// <item>The user name and password are protected together with Windows DPAPI (machine scope, see
/// <see cref="AnprDpapiSecretProtector"/>), so any Windows account on this PC that operates TruckMate can read them while a
/// copy on another PC is useless.</item>
/// <item>The file's ACL is explicit and not inherited: SYSTEM and Administrators full control, the operator group modify,
/// nobody else.</item>
/// <item>Writes are atomic (temporary file, then swap), so a crash can never leave a half-written file.</item>
/// </list>
/// </summary>
public sealed class AnprSettingsFileStore : IAnprSettingsStore
{
    private const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = global::System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    private readonly ISecretProtector _secretProtector;
    private readonly AnprSettingsFileOptions _options;
    private readonly SemaphoreSlim _fileGate = new(1, 1);

    public AnprSettingsFileStore(ISecretProtector secretProtector, AnprSettingsFileOptions options)
    {
        _secretProtector = secretProtector ?? throw new ArgumentNullException(nameof(secretProtector));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_options.FilePath))
                return AnprSettingsLoadResult.Default;

            StoredAnprSettings? stored;
            try
            {
                var bytes = await File.ReadAllBytesAsync(_options.FilePath, cancellationToken).ConfigureAwait(false);
                stored = JsonSerializer.Deserialize<StoredAnprSettings>(bytes, JsonOptions);
            }
            catch (JsonException)
            {
                return DisabledWithProblem("The saved ANPR settings file is damaged. ANPR is disabled; enter and save the settings again.");
            }
            catch (IOException)
            {
                return DisabledWithProblem("The saved ANPR settings file could not be read. ANPR is disabled; check the TruckMate Config folder.");
            }
            catch (UnauthorizedAccessException)
            {
                return DisabledWithProblem("Access to the saved ANPR settings file was denied for this Windows account. ANPR is disabled; ask an administrator to check the permissions of the TruckMate Config folder.");
            }

            if (stored is null || stored.Version != CurrentVersion)
                return DisabledWithProblem("The saved ANPR settings are in an unknown format. ANPR is disabled; save the settings again.");

            string? problem = null;

            var (username, password, frontProblem) = UnprotectCredentials(stored.ProtectedCredentials, "camera");
            problem = Join(problem, frontProblem);

            var mode = Enum.TryParse<AnprAuthenticationMode>(stored.AuthenticationMode, ignoreCase: true, out var parsedMode)
                ? parsedMode
                : AnprAuthenticationMode.Digest;

            var backCamera = AnprCameraEndpointSettings.Disabled;
            if (stored.BackCamera is { } storedBack)
            {
                var (backUser, backPass, backProblem) = UnprotectCredentials(storedBack.ProtectedCredentials, "Back camera");
                problem = Join(problem, backProblem);

                var backMode = Enum.TryParse<AnprAuthenticationMode>(storedBack.AuthenticationMode, ignoreCase: true, out var parsedBackMode)
                    ? parsedBackMode
                    : AnprAuthenticationMode.Digest;

                backCamera = new AnprCameraEndpointSettings(
                    storedBack.Enabled,
                    storedBack.CameraApiUrl ?? string.Empty,
                    backUser,
                    backPass,
                    backMode,
                    storedBack.SnapshotUrl);
            }

            // A file written before the setting existed has no value: use the default. A value outside the allowed range
            // (hand-edited file) is replaced by the default and reported.
            var stalePlateSeconds = AnprStalePlateProtection.DefaultSeconds;
            if (stored.StalePlateProtectionSeconds is { } storedSeconds)
            {
                if (AnprStalePlateProtection.IsValid(storedSeconds))
                {
                    stalePlateSeconds = storedSeconds;
                }
                else
                {
                    problem = Join(problem,
                        $"The saved Stale Plate Protection Duration ({storedSeconds} s) is outside {AnprStalePlateProtection.MinSeconds} to {AnprStalePlateProtection.MaxSeconds} seconds; the default of {AnprStalePlateProtection.DefaultSeconds} seconds is used.");
                }
            }

            var settings = new AnprCameraSettings(
                stored.Enabled,
                stored.CameraApiUrl ?? string.Empty,
                username,
                password,
                mode,
                stalePlateSeconds,
                stored.SnapshotUrl,
                backCamera);

            // Existing settings keep working, but a broken access-group configuration is reported on every load.
            problem = Join(problem, GetAccessPolicyProblem());

            return new AnprSettingsLoadResult(settings, problem);
        }
        finally
        {
            _fileGate.Release();
        }
    }

    public async Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Fail closed: if the configured security group cannot be used, write nothing (and do not fall back to a broader group).
        var accessProblem = GetAccessPolicyProblem();
        if (accessProblem is not null)
            throw new AnprSettingsAccessException(accessProblem);

        var protectedCredentials = ProtectCredentials(settings.Username, settings.HasPassword, settings.Password);
        StoredEndpointSettings? storedBackCamera = null;
        if (settings.BackCamera.HasAnyConfiguration)
        {
            storedBackCamera = new StoredEndpointSettings
            {
                Enabled = settings.BackCamera.IsEnabled,
                CameraApiUrl = settings.BackCamera.CameraApiUrl,
                SnapshotUrl = string.IsNullOrWhiteSpace(settings.BackCamera.SnapshotUrl) ? null : settings.BackCamera.SnapshotUrl,
                AuthenticationMode = settings.BackCamera.AuthenticationMode.ToString(),
                ProtectedCredentials = ProtectCredentials(
                    settings.BackCamera.Username,
                    settings.BackCamera.HasPassword,
                    settings.BackCamera.Password)
            };
        }

        var stored = new StoredAnprSettings
        {
            Version = CurrentVersion,
            Enabled = settings.IsEnabled,
            CameraApiUrl = settings.CameraApiUrl,
            SnapshotUrl = string.IsNullOrWhiteSpace(settings.SnapshotUrl) ? null : settings.SnapshotUrl,
            AuthenticationMode = settings.AuthenticationMode.ToString(),
            StalePlateProtectionSeconds = settings.StalePlateProtectionSeconds,
            ProtectedCredentials = protectedCredentials,
            BackCamera = storedBackCamera
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(stored, JsonOptions);

        await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_options.FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            // Write beside the target and swap, so a crash can never leave a half-written settings file behind.
            var temporaryPath = _options.FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporaryPath, json, cancellationToken).ConfigureAwait(false);

                File.Move(temporaryPath, _options.FilePath, overwrite: true);

                // Restrict the final file only after the swap: the saving account must still be able to move its own temporary
                // file, even when the configured operator group does not include it. A later save by an account that is not
                // authorised fails at the swap, which is the intended behaviour.
                if (_options.RestrictFileAccess)
                    TryRestrictAccess(_options.FilePath, _options.OperatorGroup);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    try
                    {
                        File.Delete(temporaryPath);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }
        finally
        {
            _fileGate.Release();
        }
    }

    private static AnprSettingsLoadResult DisabledWithProblem(string problem) =>
        new(AnprCameraSettings.Disabled, problem);

    /// <summary>
    /// Explains why the configured operator group cannot be used, or null when the policy is fine (no group configured, or
    /// a group that resolves and is not a broad one such as Everyone or Authenticated Users).
    /// </summary>
    private string? GetAccessPolicyProblem()
    {
        if (!_options.RestrictFileAccess || string.IsNullOrWhiteSpace(_options.OperatorGroup))
            return null;

        return ResolveOperatorGroup(_options.OperatorGroup, out _);
    }

    /// <summary>
    /// The identities that may use the settings file: SYSTEM and Administrators (full control) and the operator group
    /// (modify, so the Super Admin can change settings from whichever Windows account runs TruckMate). Throws
    /// <see cref="AnprSettingsAccessException"/> when a configured group cannot be used.
    /// </summary>
    [global::System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static IReadOnlyList<(SecurityIdentifier Sid, FileSystemRights Rights)> ResolveAccessList(string? operatorGroup)
    {
        SecurityIdentifier operators;
        if (string.IsNullOrWhiteSpace(operatorGroup))
        {
            operators = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        }
        else
        {
            var error = ResolveOperatorGroup(operatorGroup, out var resolved);
            if (error is not null || resolved is null)
                throw new AnprSettingsAccessException(error ?? "The configured ANPR operator group cannot be used.");

            operators = resolved;
        }

        return new[]
        {
            (new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl),
            (new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl),
            (operators, FileSystemRights.Modify | FileSystemRights.Synchronize)
        };
    }

    /// <summary>Returns an error message (and no SID) when the group cannot be resolved or is too broad for credentials.</summary>
    private static string? ResolveOperatorGroup(string groupName, out SecurityIdentifier? sid)
    {
        sid = null;

        if (!OperatingSystem.IsWindows())
            return null;

        return ResolveOperatorGroupWindows(groupName, out sid);
    }

    [global::System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? ResolveOperatorGroupWindows(string groupName, out SecurityIdentifier? sid)
    {
        sid = null;
        const string consequence =
            " ANPR settings cannot be saved until Anpr:OperatorGroup in appsettings.json is corrected; the existing settings stay in effect and access was NOT widened to the Users group.";

        try
        {
            var resolved = (SecurityIdentifier)new NTAccount(groupName).Translate(typeof(SecurityIdentifier));

            if (resolved.IsWellKnown(WellKnownSidType.WorldSid)
                || resolved.IsWellKnown(WellKnownSidType.AnonymousSid)
                || resolved.IsWellKnown(WellKnownSidType.AuthenticatedUserSid)
                || resolved.IsWellKnown(WellKnownSidType.NullSid))
            {
                return $"The Windows group '{groupName}' configured as Anpr:OperatorGroup is too broad to protect camera credentials (Everyone, Anonymous and Authenticated Users are not accepted)." + consequence;
            }

            sid = resolved;
            return null;
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or ArgumentException or SystemException)
        {
            return $"The Windows group '{groupName}' configured as Anpr:OperatorGroup cannot be resolved on this computer." + consequence;
        }
    }

    private static string? Join(string? first, string? second) =>
        string.IsNullOrWhiteSpace(first) ? second : string.IsNullOrWhiteSpace(second) ? first : first + " " + second;

    private static void TryRestrictAccess(string path, string? operatorGroup)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            foreach (var (sid, rights) in ResolveAccessList(operatorGroup))
                security.AddAccessRule(new FileSystemAccessRule(sid, rights, AccessControlType.Allow));

            new FileInfo(path).SetAccessControl(security);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException
                                       or InvalidOperationException)
        {
            // Hardening is best effort; the credentials are DPAPI-protected regardless. (A group that cannot be used was
            // already rejected before anything was written.)
        }
    }

    private (string Username, string? Password, string? Problem) UnprotectCredentials(string? protectedCredentials, string label)
    {
        if (string.IsNullOrWhiteSpace(protectedCredentials))
            return (string.Empty, null, null);

        try
        {
            var credentials = JsonSerializer.Deserialize<StoredCredentials>(
                _secretProtector.Unprotect(protectedCredentials), JsonOptions);
            var username = credentials?.Username ?? string.Empty;
            var password = string.IsNullOrEmpty(credentials?.Password) ? null : credentials!.Password;
            return (username, password, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (string.Empty, null, $"The saved {label} credentials cannot be read on this computer. Enter the user name and password again and save.");
        }
    }

    private string? ProtectCredentials(string username, bool hasPassword, string? password)
    {
        if (string.IsNullOrEmpty(username) && !hasPassword)
            return null;

        return _secretProtector.Protect(JsonSerializer.Serialize(
            new StoredCredentials { Username = username, Password = password }, JsonOptions));
    }

    private sealed class StoredAnprSettings
    {
        public int Version { get; set; }
        public bool Enabled { get; set; }
        public string? CameraApiUrl { get; set; }
        public string? SnapshotUrl { get; set; }
        public string? AuthenticationMode { get; set; }
        public int? StalePlateProtectionSeconds { get; set; }
        public string? ProtectedCredentials { get; set; }
        public StoredEndpointSettings? BackCamera { get; set; }
    }

    private sealed class StoredEndpointSettings
    {
        public bool Enabled { get; set; }
        public string? CameraApiUrl { get; set; }
        public string? SnapshotUrl { get; set; }
        public string? AuthenticationMode { get; set; }
        public string? ProtectedCredentials { get; set; }
    }

    private sealed class StoredCredentials
    {
        public string? Username { get; set; }
        public string? Password { get; set; }
    }
}
