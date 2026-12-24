using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Abstractions.System;

namespace TruckMate.Presentation.Wpf.Services;

public sealed class GlobalExceptionHandler
{
    private readonly IServiceScopeFactory _scopeFactory;

    public GlobalExceptionHandler(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task HandleAsync(
        Exception exception,
        string title,
        string? source = null,
        ExceptionLogContext? context = null)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var logger = scope.ServiceProvider.GetRequiredService<IExceptionLogger>();
            if (context is null)
                await logger.LogAsync(exception, title, source);
            else
                await logger.LogAsync(exception, title, source, context);
        }
        catch
        {
            // Never throw from the exception logger itself.
        }
    }
}
