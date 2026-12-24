namespace TruckMate.Application.Abstractions.System;

public interface IExceptionLogger
{
    Task LogAsync(
        Exception exception,
        string title,
        string? source = null,
        CancellationToken cancellationToken = default);

    Task LogAsync(
        Exception exception,
        string title,
        string? source,
        ExceptionLogContext context,
        CancellationToken cancellationToken = default);
}
