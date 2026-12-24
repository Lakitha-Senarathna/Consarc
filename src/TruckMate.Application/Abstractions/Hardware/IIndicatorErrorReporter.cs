namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorErrorReporter
{
    Task ReportAsync(
        string source,
        string category,
        string message,
        string? details,
        CancellationToken cancellationToken = default);
}