using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace TruckMate.Infrastructure.Persistence.LocalDb;

/// <summary>The Windows account that owns the LocalDB database files (LocalDB instances belong to one Windows user).</summary>
public sealed record WindowsAccountInfo(string Sid, string Name)
{
    [SupportedOSPlatform("windows")]
    public static WindowsAccountInfo Current()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new InvalidOperationException("The current Windows account has no SID.");
        return new WindowsAccountInfo(sid, identity.Name);
    }
}

/// <summary>Contents of database-owner.json: which Windows account's LocalDB instance owns the files in the folder.</summary>
public sealed record LocalDbOwnerMarker(int Version, string OwnerSid, string OwnerAccount, string Database, string Instance, DateTime CreatedUtc);

/// <summary>
/// The Consarc Database folder: created by the application (so the operator's Windows account owns it), protected so only
/// SYSTEM, Administrators and that account can read or change the files, and carrying an owner marker so another Windows
/// account never silently creates a second, empty database next to it.
/// </summary>
public sealed class LocalDbDatabaseFolder
{
    public const string OwnerMarkerFileName = "database-owner.json";
    public const string LockFileName = ".truckmate-db-init.lock";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public LocalDbDatabaseFolder(string directory, string databaseName)
    {
        Directory = Path.GetFullPath(directory);
        DataFilePath = Path.Combine(Directory, databaseName + ".mdf");
        LogFilePath = Path.Combine(Directory, databaseName + "_log.ldf");
        OwnerMarkerPath = Path.Combine(Directory, OwnerMarkerFileName);
        LockPath = Path.Combine(Directory, LockFileName);
    }

    public string Directory { get; }
    public string DataFilePath { get; }
    public string LogFilePath { get; }
    public string OwnerMarkerPath { get; }
    public string LockPath { get; }

    /// <summary>
    /// Creates the folder when missing and applies the protected permissions (new folder only: an existing folder keeps
    /// its permissions). Then proves this account can write to it. Never touches files that are already there.
    /// </summary>
    public void PrepareForUse(WindowsAccountInfo account)
    {
        try
        {
            if (!global::System.IO.Directory.Exists(Directory))
            {
                global::System.IO.Directory.CreateDirectory(Directory);
                if (OperatingSystem.IsWindows())
                    ApplyProtectedPermissions(account);
            }

            var probe = Path.Combine(Directory, $".write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new LocalDbException(
                LocalDbFailureKind.FolderNotAccessible,
                $"This Windows account cannot use the TruckMate database folder:{Environment.NewLine}{Directory}{Environment.NewLine}{Environment.NewLine}" +
                "The database belongs to the Windows account that first started TruckMate on this PC. Sign in with that account, " +
                "or ask your administrator. No new database was created.",
                ex);
        }
    }

    public LocalDbOwnerMarker? ReadOwnerMarker()
    {
        if (!File.Exists(OwnerMarkerPath))
            return null;

        try
        {
            var marker = JsonSerializer.Deserialize<LocalDbOwnerMarker>(File.ReadAllText(OwnerMarkerPath), Json);
            return marker is { OwnerSid.Length: > 0 } ? marker : throw new InvalidDataException("The owner marker is incomplete.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
        {
            throw new LocalDbException(
                LocalDbFailureKind.UnknownExistingFiles,
                $"The database owner file '{OwnerMarkerPath}' is damaged. TruckMate did not change the database. Please contact system support.",
                ex);
        }
    }

    public void WriteOwnerMarker(WindowsAccountInfo account, string database, string instance)
    {
        var marker = new LocalDbOwnerMarker(1, account.Sid, account.Name, database, instance, DateTime.UtcNow);
        File.WriteAllText(OwnerMarkerPath, JsonSerializer.Serialize(marker, Json));
    }

    [SupportedOSPlatform("windows")]
    private void ApplyProtectedPermissions(WindowsAccountInfo account)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(account.Sid), FileSystemRights.Modify | FileSystemRights.Synchronize, inherit, PropagationFlags.None, AccessControlType.Allow));

        new DirectoryInfo(Directory).SetAccessControl(security);
    }
}
