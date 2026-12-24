using System;
using System.Windows.Input;

namespace TruckMate.Presentation.Wpf.Common;

public sealed class RelayCommand<T> : ICommand
{
    private readonly Action<T?> _execute;
    private readonly Predicate<T?>? _canExecute;

    public event EventHandler? CanExecuteChanged;

    public RelayCommand(Action<T?> execute, Predicate<T?>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter)
    {
        if (_canExecute is null)
            return true;

        if (parameter is null)
            return _canExecute(default);

        if (parameter is T validParameter)
            return _canExecute(validParameter);

        return false;
    }

    public void Execute(object? parameter)
    {
        if (parameter is null)
        {
            _execute(default);
            return;
        }

        if (parameter is T validParameter)
        {
            _execute(validParameter);
        }
    }

    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}