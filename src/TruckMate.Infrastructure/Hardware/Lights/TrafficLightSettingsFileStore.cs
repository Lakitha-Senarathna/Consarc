using System.Text.Json;
using System.Text.Json.Serialization;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Lights;

namespace TruckMate.Infrastructure.Hardware.Lights;

/// <summary>
/// Stores per-workstation ESP32 traffic light serial settings in JSON under TruckMate's Config folder.
/// Writes are atomic (temp file + swap).
/// </summary>
public sealed class TrafficLightSettingsFileStore : ITrafficLightSettingsStore
{
    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _fileGate = new(1, 1);

    public TrafficLightSettingsFileStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A settings file path is required.", nameof(filePath));

        _filePath = filePath;
    }

    public async Task<TrafficLightSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath))
                return TrafficLightSettingsLoadResult.Default;

            StoredTrafficLightSettings? stored;
            try
            {
                var bytes = await File.ReadAllBytesAsync(_filePath, cancellationToken).ConfigureAwait(false);
                stored = JsonSerializer.Deserialize<StoredTrafficLightSettings>(bytes, JsonOptions);
            }
            catch (JsonException)
            {
                return DisabledWithProblem("The saved traffic light settings file is damaged. Traffic light is disabled; enter and save settings again.");
            }
            catch (IOException)
            {
                return DisabledWithProblem("The saved traffic light settings file could not be read. Check the TruckMate Config folder.");
            }
            catch (UnauthorizedAccessException)
            {
                return DisabledWithProblem("Access to the saved traffic light settings file was denied.");
            }

            if (stored is null || stored.Version != CurrentVersion)
                return DisabledWithProblem("The saved traffic light settings are in an unknown format. Save the settings again.");

            var baudRate = stored.BaudRate > 0 ? stored.BaudRate : TrafficLightSettings.DefaultBaudRate;
            var settings = new TrafficLightSettings(stored.Enabled, stored.PortName ?? string.Empty, baudRate);

            return new TrafficLightSettingsLoadResult(settings, null);
        }
        finally
        {
            _fileGate.Release();
        }
    }

    public async Task SaveAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var stored = new StoredTrafficLightSettings
        {
            Version = CurrentVersion,
            Enabled = settings.IsEnabled,
            PortName = settings.PortName,
            BaudRate = settings.BaudRate
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(stored, JsonOptions);

        await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, _filePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }
        }
        finally
        {
            _fileGate.Release();
        }
    }

    private static TrafficLightSettingsLoadResult DisabledWithProblem(string problem) =>
        new(TrafficLightSettings.Disabled, problem);

    private sealed class StoredTrafficLightSettings
    {
        public int Version { get; set; }
        public bool Enabled { get; set; }
        public string? PortName { get; set; }
        public int BaudRate { get; set; }
    }
}
