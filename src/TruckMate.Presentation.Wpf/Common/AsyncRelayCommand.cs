using System.Windows.Input;

namespace TruckMate.Presentation.Wpf.Common;

public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<CancellationToken, Task> _execute;
    private readonly Func<bool>? _canExecute;
    private CancellationTokenSource? _executionCts;
    private bool _isExecuting;

    public static Func<Exception, string, Task>? UnhandledExceptionHandler { get; set; }

    public event EventHandler? CanExecuteChanged;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = _ => execute();
        _canExecute = canExecute;
    }

    public AsyncRelayCommand(Func<CancellationToken, Task> execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter)
    {
        if (_isExecuting)
            return false;

        return _canExecute?.Invoke() ?? true;
    }

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter))
            return;

        try
        {
            _isExecuting = true;
            _executionCts = new CancellationTokenSource();
            RaiseCanExecuteChanged();
            await _execute(_executionCts.Token);
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"Async command cancelled: {_execute.Method.Name}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            if (UnhandledExceptionHandler is not null)
            {
                try
                {
                    await UnhandledExceptionHandler(ex, _execute.Method.Name);
                }
                catch
                {
                    System.Diagnostics.Trace.TraceError("AsyncRelayCommand exception handler failed.");
                }
            }
        }
        finally
        {
            _executionCts?.Dispose();
            _executionCts = null;
            _isExecuting = false;
            RaiseCanExecuteChanged();
        }
    }

    public void Cancel()
    {
        _executionCts?.Cancel();
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
