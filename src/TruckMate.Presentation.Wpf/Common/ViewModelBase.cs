using System.ComponentModel;
using System.Runtime.CompilerServices;
using TruckMate.Application.Abstractions.System;

namespace TruckMate.Presentation.Wpf.Common;

public abstract class ViewModelBase : INotifyPropertyChanged, IDisposable
{
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _isDisposed;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected CancellationToken DisposalToken => _disposeCts.Token;
    protected bool IsDisposed => _isDisposed;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    protected bool SetProperty<T>(ref T backingField, T value, [CallerMemberName] string? propertyName = null)
    {
        if (_isDisposed)
            return false;

        if (EqualityComparer<T>.Default.Equals(backingField, value))
            return false;

        backingField = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected static async Task ExecuteLoggedAsync(
        Func<Task> operation,
        IExceptionLogger exceptionLogger,
        string title,
        string source,
        Action<Exception>? onException = null,
        ExceptionLogContext? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(exceptionLogger, ex, title, source, context, cancellationToken);
            onException?.Invoke(ex);
        }
    }

    protected static async Task LogSafelyAsync(
        IExceptionLogger exceptionLogger,
        Exception exception,
        string title,
        string source,
        ExceptionLogContext? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (context is null)
                await exceptionLogger.LogAsync(exception, title, source, cancellationToken);
            else
                await exceptionLogger.LogAsync(exception, title, source, context, cancellationToken);
        }
        catch
        {
            System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    public virtual void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        _disposeCts.Cancel();
        _disposeCts.Dispose();
    }
}
