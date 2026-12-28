namespace TruckMate.Infrastructure.Anpr;

/// <summary>
/// Tunable limits and timings of the ANPR camera connection. Defaults are the production values; tests shorten them.
/// </summary>
public sealed class AnprServiceOptions
{
    /// <summary>Time allowed to open the connection and receive the response headers (includes the Digest round trip).</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Overall limit for the Test Connection button.</summary>
    public TimeSpan TestTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// If nothing at all (events or camera heartbeat) arrives for this long the stream is treated as dead and reconnected.
    /// Hikvision cameras send a heartbeat roughly every 10 seconds.
    /// </summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Reconnect back-off schedule; the last value repeats. Default 2s, 5s, 10s, 20s, 30s.</summary>
    public IReadOnlyList<TimeSpan> ReconnectDelays { get; init; } = new[]
    {
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(30)
    };

    /// <summary>Random extra delay added to each reconnect, as a fraction of the delay (capped by <see cref="MaxJitter"/>).</summary>
    public double JitterFraction { get; init; } = 0.2;

    public TimeSpan MaxJitter { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A connection must stay up this long before the back-off restarts from the first delay.</summary>
    public TimeSpan StableConnectionThreshold { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Wait between attempts after the camera rejected the credentials (cameras lock accounts after a few failures).</summary>
    public TimeSpan AuthFailureRetryDelay { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>After this many consecutive authentication failures automatic retries stop until the settings are saved again.</summary>
    public int MaxAuthFailures { get; init; } = 3;

    /// <summary>The same plate reported again within this window (sliding) is a duplicate and is not published.</summary>
    public TimeSpan DuplicateWindow { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Largest XML/JSON event accepted; bigger text parts are skipped without being buffered.</summary>
    public int MaxEventBytes { get; init; } = 256 * 1024;

    /// <summary>Largest single part (for example a JPEG) that is skipped; a larger declared length means framing is lost.</summary>
    public long MaxPartBytes { get; init; } = 32L * 1024 * 1024;

    /// <summary>Largest JPEG/image part buffered from the event stream or snapshot URL (2 MB).</summary>
    public int MaxSnapshotBytes { get; init; } = 2 * 1024 * 1024;

    /// <summary>Maximum age of a stream-captured snapshot before falling back to the HTTP snapshot URL.</summary>
    public TimeSpan SnapshotMaxAge { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>Timeout for fetching a fallback HTTP snapshot when saving a weigh transaction.</summary>
    public TimeSpan SnapshotFetchTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>How long Stop/Apply waits for the previous listener task to finish.</summary>
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(5);
}
