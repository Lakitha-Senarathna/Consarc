using System;
using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

public sealed class OperatorTransactionsViewModel : ViewModelBase
{
    private readonly TransactionApplicationService _transactionService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly EventHandler<IndicatorReading> _readingChangedHandler;

    private string _vehicleNumber = string.Empty;
    private TransactionStatus? _selectedStatus;
    private WeighTransactionDto? _selectedTransaction;
    private bool _isBusy;

    private readonly IIndicatorStateStore _indicatorStateStore;

    private string _currentWeight = "0";
    public string CurrentWeight
    {
        get => _currentWeight;
        set
        {
            _currentWeight = value;
            OnPropertyChanged();
        }
    }

    private bool _isWeightStable;
    public bool IsWeightStable
    {
        get => _isWeightStable;
        set
        {
            _isWeightStable = value;
            OnPropertyChanged();
        }
    }

    public string VehicleNumber
    {
        get => _vehicleNumber;
        set => SetProperty(ref _vehicleNumber, value);
    }

    public TransactionStatus? SelectedStatus
    {
        get => _selectedStatus;
        set => SetProperty(ref _selectedStatus, value);
    }

    public WeighTransactionDto? SelectedTransaction
    {
        get => _selectedTransaction;
        set => SetProperty(ref _selectedTransaction, value);
    }

    public ObservableCollection<TransactionStatus> StatusList { get; } =
        new(Enum.GetValues<TransactionStatus>());

    public ObservableCollection<WeighTransactionDto> Transactions { get; } = new();

    public AsyncRelayCommand SearchCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
                SearchCommand.RaiseCanExecuteChanged();
        }
    }

    public OperatorTransactionsViewModel(
        TransactionApplicationService transactionService,
        IIndicatorStateStore indicatorStateStore,
        IExceptionLogger exceptionLogger)
    {
        _transactionService = transactionService;
        _exceptionLogger = exceptionLogger;
        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy);
        _indicatorStateStore = indicatorStateStore;

        var current = _indicatorStateStore.CurrentReading;
        CurrentWeight = current.DisplayWeight;
        IsWeightStable = IsUsableStableReading(current);

        _readingChangedHandler = (_, reading) =>
        {
            if (IsDisposed)
                return;

            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsDisposed)
                    return;

                CurrentWeight = reading.DisplayWeight;
                IsWeightStable = IsUsableStableReading(reading);
            }));
        };
        _indicatorStateStore.ReadingChanged += _readingChangedHandler;
    }

    private static bool IsUsableStableReading(IndicatorReading reading)
    {
        return reading.IsOnline &&
               reading.HealthStatus == IndicatorHealthStatus.Online &&
               reading.IsStable;
    }

    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        try
        {
            IsBusy = true;
            cancellationToken.ThrowIfCancellationRequested();

            var results = await _transactionService.SearchAsync(VehicleNumber, SelectedStatus, cancellationToken);

            Transactions.Clear();
            foreach (var item in results)
            {
                Transactions.Add(item);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Operator transaction search failed",
                nameof(SearchAsync),
                new ExceptionLogContext { MethodName = nameof(SearchAsync), VehicleNumber = VehicleNumber },
                cancellationToken);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        SearchCommand.Cancel();
        base.Dispose();
        _indicatorStateStore.ReadingChanged -= _readingChangedHandler;
    }
}
