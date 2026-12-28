namespace TruckMate.Infrastructure.System;

public static class TruckMateRuntimePaths
{
    /// <summary>
    /// The Consarc customer's folder under ProgramData. Every runtime folder of this build (logs, config, PDFs, backups,
    /// exports) and the ANPR settings, ANPR log and ANPR credential protection live under it. Other customers' installations
    /// each have their own folder, and nothing in this one is shared with them.
    /// </summary>
    public const string CustomerDataFolderName = "TruckMate_Consarc";

    /// <summary>File name of the per-workstation ANPR settings inside <see cref="ConfigDirectory"/>.</summary>
    public const string AnprSettingsFileName = "anpr-camera.json";

    /// <summary>File name of the per-workstation ESP32 traffic light settings inside <see cref="ConfigDirectory"/>.</summary>
    public const string TrafficLightSettingsFileName = "traffic-light.json";

    /// <summary>
    /// Environment variable that redirects every runtime folder (logs, config, PDFs, backups) to another root. It exists only
    /// so development and automated UI checks never touch the real customer folder; it is not set on a customer PC.
    /// </summary>
    public const string DataRootOverrideVariable = "TRUCKMATE_DATA_ROOT";

    public static string RootDirectory { get; } = ResolveRoot(
        Environment.GetEnvironmentVariable(DataRootOverrideVariable));

    /// <summary>The Consarc root, or <paramref name="overrideRoot"/> when it is a fully qualified path (development and tests only).</summary>
    public static string ResolveRoot(string? overrideRoot)
    {
        if (!string.IsNullOrWhiteSpace(overrideRoot) && Path.IsPathFullyQualified(overrideRoot))
            return overrideRoot;

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            CustomerDataFolderName);
    }

    public static string ConfigDirectory => Path.Combine(RootDirectory, "Config");

    /// <summary>The per-workstation ANPR settings file (credentials protected with DPAPI).</summary>
    public static string AnprSettingsFile => Path.Combine(ConfigDirectory, AnprSettingsFileName);

    /// <summary>The per-workstation traffic light serial settings file.</summary>
    public static string TrafficLightSettingsFile => Path.Combine(ConfigDirectory, TrafficLightSettingsFileName);

    /// <summary>
    /// The LocalDB database files (MDF/LDF). Deliberately NOT created by <see cref="EnsureDirectories"/>: the database
    /// provisioner creates it with protected permissions owned by the operator's Windows account.
    /// </summary>
    public static string DatabaseDirectory => Path.Combine(RootDirectory, "Database");

    public static string ExportDirectory => Path.Combine(RootDirectory, "Exports");

    public static string LogDirectory => Path.Combine(RootDirectory, "Logs");

    public static string PdfDirectory => Path.Combine(RootDirectory, "PDF");

    public static string SnapshotsDirectory => Path.Combine(RootDirectory, "Snapshots");

    public static string BackupDirectory => Path.Combine(RootDirectory, "Backups");

    public static string DatabaseBackupDirectory => Path.Combine(BackupDirectory, "Database");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(ExportDirectory);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(PdfDirectory);
        Directory.CreateDirectory(SnapshotsDirectory);
        Directory.CreateDirectory(BackupDirectory);
        Directory.CreateDirectory(DatabaseBackupDirectory);
    }
}
