namespace TruckMate.Application.Abstractions.Anpr;

/// <summary>
/// Diagnostic log of the ANPR feature. It is a plain local log file, so the ANPR background service, its settings and its
/// error reporting never depend on SQL Server or EF Core being reachable. Implementations must never throw and must never
/// write secrets.
/// </summary>
public interface IAnprEventLog
{
    void Info(string message);

    void Error(string message, Exception? exception = null);
}
