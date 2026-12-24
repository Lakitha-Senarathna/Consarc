using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.System;

public sealed class DatabaseExceptionLogger : IExceptionLogger
{
    private const int MaxMessageLength = 4000;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IUserContext _userContext;

    public DatabaseExceptionLogger(
        IServiceScopeFactory scopeFactory,
        IUserContext userContext)
    {
        _scopeFactory = scopeFactory;
        _userContext = userContext;
    }

    public Task LogAsync(
        Exception exception,
        string title,
        string? source = null,
        CancellationToken cancellationToken = default)
    {
        return LogAsync(exception, title, source, new ExceptionLogContext(), cancellationToken);
    }

    public async Task LogAsync(
        Exception exception,
        string title,
        string? source,
        ExceptionLogContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var enrichedContext = EnrichWithCurrentUser(context);
        var severity = GetSeverity(exception);
        var message = BuildMessage(exception, enrichedContext);
        var stackTrace = BuildStackTrace(exception, enrichedContext);

        var entity = new SystemErrorReport(
            title: Trim(title, 300),
            message: Trim(message, MaxMessageLength),
            stackTrace: stackTrace,
            source: Trim(source ?? enrichedContext?.MethodName ?? exception.Source, 500),
            severity: severity,
            occurredAtUtc: DateTime.UtcNow);

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<ISystemErrorReportRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await repository.AddAsync(entity, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception loggingException)
        {
            await WriteFallbackLogAsync(
                exception,
                loggingException,
                title,
                source,
                enrichedContext,
                CancellationToken.None);
        }
    }

    private ExceptionLogContext? EnrichWithCurrentUser(ExceptionLogContext? context)
    {
        try
        {
            var currentUser = _userContext.GetCurrentUser();
            if (!currentUser.IsAuthenticated)
                return context;

            var enriched = context ?? new ExceptionLogContext();

            return new ExceptionLogContext
            {
                MethodName = enriched.MethodName,
                TransactionNumber = enriched.TransactionNumber,
                VehicleNumber = enriched.VehicleNumber,
                UserId = enriched.UserId ?? currentUser.UserId,
                Username = string.IsNullOrWhiteSpace(enriched.Username) ? currentUser.Username : enriched.Username
            }.CopyPropertiesFrom(enriched);
        }
        catch
        {
            return context;
        }
    }

    private static ErrorSeverity GetSeverity(Exception exception)
    {
        return exception switch
        {
            OutOfMemoryException => ErrorSeverity.Critical,
            StackOverflowException => ErrorSeverity.Critical,
            UnauthorizedAccessException => ErrorSeverity.Error,
            TimeoutException => ErrorSeverity.Warning,
            OperationCanceledException => ErrorSeverity.Warning,
            InvalidOperationException => ErrorSeverity.Error,
            _ => ErrorSeverity.Error
        };
    }

    private static string BuildMessage(Exception exception, ExceptionLogContext? context)
    {
        var builder = new StringBuilder(exception.Message);

        if (!string.IsNullOrWhiteSpace(context?.TransactionNumber))
            builder.Append($" | Transaction: {context.TransactionNumber}");

        if (!string.IsNullOrWhiteSpace(context?.VehicleNumber))
            builder.Append($" | Vehicle: {context.VehicleNumber}");

        if (!string.IsNullOrWhiteSpace(context?.Username))
            builder.Append($" | User: {context.Username}");
        else if (context?.UserId is not null)
            builder.Append($" | UserId: {context.UserId}");

        return builder.ToString();
    }

    private static string BuildStackTrace(Exception exception, ExceptionLogContext? context)
    {
        var builder = new StringBuilder();
        AppendContext(builder, context);
        builder.AppendLine(exception.ToString());
        return builder.ToString();
    }

    private static void AppendContext(StringBuilder builder, ExceptionLogContext? context)
    {
        if (context is null)
            return;

        builder.AppendLine("Context:");
        AppendIfPresent(builder, "Method", context.MethodName);
        AppendIfPresent(builder, "TransactionNumber", context.TransactionNumber);
        AppendIfPresent(builder, "VehicleNumber", context.VehicleNumber);
        AppendIfPresent(builder, "UserId", context.UserId?.ToString());
        AppendIfPresent(builder, "Username", context.Username);

        foreach (var pair in context.Properties)
            AppendIfPresent(builder, pair.Key, pair.Value);

        builder.AppendLine();
    }

    private static void AppendIfPresent(StringBuilder builder, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            builder.AppendLine($"{key}: {value}");
    }

    private static async Task WriteFallbackLogAsync(
        Exception exception,
        Exception loggingException,
        string title,
        string? source,
        ExceptionLogContext? context,
        CancellationToken cancellationToken)
    {
        try
        {
            var directory = TruckMateRuntimePaths.LogDirectory;
            Directory.CreateDirectory(directory);

            var path = Path.Combine(directory, $"system-errors-{DateTime.UtcNow:yyyyMMdd}.log");
            var builder = new StringBuilder()
                .AppendLine("------------------------------------------------------------")
                .AppendLine($"UTC: {DateTime.UtcNow:O}")
                .AppendLine($"Title: {title}")
                .AppendLine($"Source: {source ?? context?.MethodName ?? exception.Source}")
                .AppendLine("Original exception:");

            AppendContext(builder, context);
            builder.AppendLine(exception.ToString());
            builder.AppendLine();
            builder.AppendLine("DB logging failure:");
            builder.AppendLine(loggingException.ToString());

            await File.AppendAllTextAsync(path, builder.ToString(), cancellationToken);
        }
        catch
        {
            global::System.Diagnostics.Trace.TraceError(exception.ToString());
            global::System.Diagnostics.Trace.TraceError(loggingException.ToString());
        }
    }

    private static string Trim(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}

internal static class ExceptionLogContextExtensions
{
    public static ExceptionLogContext CopyPropertiesFrom(
        this ExceptionLogContext target,
        ExceptionLogContext source)
    {
        foreach (var pair in source.Properties)
            target.Add(pair.Key, pair.Value);

        return target;
    }
}
