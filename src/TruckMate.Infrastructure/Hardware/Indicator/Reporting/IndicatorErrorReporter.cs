using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.System;

namespace TruckMate.Infrastructure.Hardware.Indicator.Reporting;

public sealed class IndicatorErrorReporter : IIndicatorErrorReporter
{
    private static readonly TimeSpan DuplicateReportWindow = TimeSpan.FromMinutes(5);
    private const int MaxTrackedReportKeys = 256;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly object _sync = new();
    private readonly Dictionary<string, DateTime> _lastReported = new();

    public IndicatorErrorReporter(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task ReportAsync(
        string source,
        string category,
        string message,
        string? details,
        CancellationToken cancellationToken = default)
    {
        string key = $"{source}|{category}|{message}";
        DateTime now = DateTime.UtcNow;

        lock (_sync)
        {
            if (_lastReported.TryGetValue(key, out var last) &&
                now - last < DuplicateReportWindow)
            {
                return;
            }

            _lastReported[key] = now;
            if (_lastReported.Count > MaxTrackedReportKeys)
            {
                var oldest = _lastReported.MinBy(x => x.Value);
                _lastReported.Remove(oldest.Key);
            }
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var logger = scope.ServiceProvider.GetRequiredService<IExceptionLogger>();
            var exception = new InvalidOperationException(details is null ? message : $"{message}{Environment.NewLine}{details}");
            await logger.LogAsync(
                exception,
                category,
                source,
                new ExceptionLogContext
                {
                    MethodName = nameof(ReportAsync)
                }
                .Add("HardwareSource", source)
                .Add("Category", category),
                cancellationToken);
        }
        catch
        {
            global::System.Diagnostics.Trace.TraceError(
                $"[INDICATOR ERROR] Source={source}, Category={category}, Message={message}, Details={details}");
        }
    }
}
