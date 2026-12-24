using System.Text;
using TruckMate.Application.Abstractions.Anpr;

namespace TruckMate.Infrastructure.Anpr;

/// <summary>
/// Writes the ANPR diagnostic log to <c>anpr-yyyyMMdd.log</c> in the TruckMate log folder. Never throws, never blocks the
/// caller for more than a short file append, caps the size per day, and removes old files. Exception text is trimmed to type
/// and message: stack traces and inner exceptions are not written, and nothing here ever receives a password.
/// </summary>
public sealed class FileAnprEventLog : IAnprEventLog
{
    private const long MaxBytesPerDay = 2 * 1024 * 1024;
    private const int MaxMessageLength = 600;
    private const int KeepDays = 14;

    private readonly string _directory;
    private readonly Func<DateTime> _utcNow;
    private readonly object _sync = new();
    private bool _pruned;
    private DateTime _fullNoticeDay = DateTime.MinValue;

    public FileAnprEventLog(string directory, Func<DateTime>? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A log directory is required.", nameof(directory));

        _directory = directory;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public void Info(string message) => Write("INFO ", message);

    public void Error(string message, Exception? exception = null)
    {
        var text = exception is null ? message : $"{message} | {exception.GetType().Name}: {exception.Message}";
        Write("ERROR", text);
    }

    private void Write(string level, string message)
    {
        try
        {
            var now = _utcNow();
            var line = $"{now:yyyy-MM-dd HH:mm:ss.fff}Z {level} {Sanitize(message)}{Environment.NewLine}";

            lock (_sync)
            {
                Directory.CreateDirectory(_directory);
                var path = Path.Combine(_directory, $"anpr-{now:yyyyMMdd}.log");

                if (File.Exists(path) && new FileInfo(path).Length > MaxBytesPerDay)
                {
                    if (_fullNoticeDay.Date != now.Date)
                    {
                        _fullNoticeDay = now;
                        File.AppendAllText(path, $"{now:yyyy-MM-dd HH:mm:ss.fff}Z WARN  Log size limit reached; further ANPR messages are dropped for today.{Environment.NewLine}", Encoding.UTF8);
                    }

                    return;
                }

                File.AppendAllText(path, line, Encoding.UTF8);
                PruneOldFiles(now);
            }
        }
        catch (Exception)
        {
            // Diagnostics must never become a problem of their own.
        }
    }

    private void PruneOldFiles(DateTime now)
    {
        if (_pruned)
            return;

        _pruned = true;
        foreach (var file in Directory.EnumerateFiles(_directory, "anpr-*.log"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < now.AddDays(-KeepDays))
                    File.Delete(file);
            }
            catch (Exception)
            {
            }
        }
    }

    private static string Sanitize(string message)
    {
        var builder = new StringBuilder(Math.Min(message.Length, MaxMessageLength));
        foreach (var ch in message)
        {
            if (builder.Length >= MaxMessageLength)
            {
                builder.Append("...");
                break;
            }

            builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        return builder.ToString();
    }
}

/// <summary>Log sink that discards everything (tests, or when no log folder is wanted).</summary>
public sealed class NullAnprEventLog : IAnprEventLog
{
    public static NullAnprEventLog Instance { get; } = new();

    public void Info(string message)
    {
    }

    public void Error(string message, Exception? exception = null)
    {
    }
}
