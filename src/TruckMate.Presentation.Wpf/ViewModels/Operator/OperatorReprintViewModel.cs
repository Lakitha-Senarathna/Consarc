using System.Collections.ObjectModel;
using System.Windows;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

public sealed class OperatorReprintViewModel : ViewModelBase
{
    private readonly TransactionApplicationService _transactionService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private string _ticketNumber = string.Empty;
    private string _vehicleNumber = string.Empty;
    private TransactionStatus? _selectedStatus;
    private WeighTransactionDto? _selectedTransaction;
    private bool _isBusy;
    private bool _isInitialized;

    public OperatorReprintViewModel(
        TransactionApplicationService transactionApplicationService,
        IExceptionLogger exceptionLogger)
    {
        _transactionService = transactionApplicationService ?? throw new ArgumentNullException(nameof(transactionApplicationService));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy);
        ReprintFullDuplicateCommand = new AsyncRelayCommand(ReprintFullDuplicateAsync, CanReprint);
    }

    public string TicketNumber
    {
        get => _ticketNumber;
        set => SetProperty(ref _ticketNumber, value);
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
        set
        {
            if (SetProperty(ref _selectedTransaction, value))
                ReprintFullDuplicateCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchCommand.RaiseCanExecuteChanged();
                ReprintFullDuplicateCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ResultCountText => $"{Transactions.Count} record(s) found";

    public ObservableCollection<TransactionStatus> StatusList { get; } =
        new(Enum.GetValues<TransactionStatus>());

    public ObservableCollection<WeighTransactionDto> Transactions { get; } = new();

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand ReprintFullDuplicateCommand { get; }

    public async Task InitializeAsync()
    {
        await _loadLock.WaitAsync();

        try
        {
            if (_isInitialized)
                return;

            // Cancelled with the page: navigating away/back creates a new page and a fresh load.
            await LoadRecentAsync(DisposalToken);
            _isInitialized = true;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private bool CanReprint()
    {
        return !IsBusy && SelectedTransaction is not null;
    }

    private async Task LoadRecentAsync(CancellationToken cancellationToken)
    {
        try
        {
            IsBusy = true;

            // Completed filter, ordering and Take(50) are applied by the database query.
            var results = await _transactionService.SearchReprintTicketsAsync(
                ticketNumber: null,
                vehicleNumber: null,
                status: TransactionStatus.Completed,
                take: 50,
                cancellationToken);

            ReplaceItems(results);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Operator reprint recent transaction load failed",
                nameof(LoadRecentAsync));

            if (!IsDisposed)
                MessageBox.Show("Recent transactions could not be loaded. The error was logged.", "TruckMate");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        if (!await _loadLock.WaitAsync(0, cancellationToken))
            return;

        try
        {
            IsBusy = true;

            var results = await _transactionService.SearchReprintTicketsAsync(
                ticketNumber: string.IsNullOrWhiteSpace(TicketNumber) ? null : TicketNumber.Trim(),
                vehicleNumber: string.IsNullOrWhiteSpace(VehicleNumber) ? null : VehicleNumber.Trim().ToUpperInvariant(),
                status: SelectedStatus,
                take: 100,
                cancellationToken);

            ReplaceItems(results);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Operator reprint search failed",
                nameof(SearchAsync));

            if (!IsDisposed)
                MessageBox.Show("Search failed. The error was logged.", "TruckMate");
        }
        finally
        {
            IsBusy = false;
            _loadLock.Release();
        }
    }

    private async Task ReprintFullDuplicateAsync(CancellationToken cancellationToken)
    {
        if (SelectedTransaction is null)
        {
            MessageBox.Show("Select a transaction first.", "TruckMate");
            return;
        }

        try
        {
            IsBusy = true;

            var result = await _transactionService.ReprintDuplicateFullTicketAsync(
                SelectedTransaction.TransactionNumber,
                cancellationToken);

            if (!result.IsSuccess)
            {
                if (!IsDisposed)
                    MessageBox.Show(result.Error ?? "Duplicate ticket could not be queued.", "TruckMate");
                return;
            }

            if (!IsDisposed)
                MessageBox.Show("Duplicate full ticket queued for printing.", "TruckMate");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Operator duplicate ticket reprint failed",
                nameof(ReprintFullDuplicateAsync));

            if (!IsDisposed)
                MessageBox.Show("Reprint failed. The error was logged.", "TruckMate");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ReplaceItems(IReadOnlyList<WeighTransactionDto> items)
    {
        Transactions.Clear();

        foreach (var item in items)
            Transactions.Add(item);

        OnPropertyChanged(nameof(ResultCountText));

        // Never auto-select: a reprint must always be an explicit choice of one ticket.
        SelectedTransaction = null;
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        SearchCommand.Cancel();
        ReprintFullDuplicateCommand.Cancel();
        // _loadLock is intentionally not disposed: an in-flight load releases it in its finally block.

        base.Dispose();
    }
}




//using System.Collections.ObjectModel;
//using System.Windows;
//using TruckMate.Application.Abstractions.System;
//using TruckMate.Application.Common;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Features.Transactions.Services;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;

//namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

//public sealed class OperatorReprintViewModel : ViewModelBase
//{
//    private readonly TransactionApplicationService _transactionService;
//    private readonly IExceptionLogger _exceptionLogger;

//    private string _vehicleNumber = string.Empty;
//    private TransactionStatus? _selectedStatus;
//    private WeighTransactionDto? _selectedTransaction;
//    private bool _isBusy;

//    public OperatorReprintViewModel(
//        TransactionApplicationService transactionApplicationService,
//        IExceptionLogger exceptionLogger)
//    {
//        _transactionService = transactionApplicationService;
//        _exceptionLogger = exceptionLogger;

//        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy);
//        ReprintFirstWeightCommand = new AsyncRelayCommand(ReprintFirstAsync, CanReprint);
//        ReprintFinalTicketCommand = new AsyncRelayCommand(ReprintFinalAsync, CanReprint);
//    }

//    public string VehicleNumber
//    {
//        get => _vehicleNumber;
//        set => SetProperty(ref _vehicleNumber, value);
//    }

//    public TransactionStatus? SelectedStatus
//    {
//        get => _selectedStatus;
//        set => SetProperty(ref _selectedStatus, value);
//    }

//    public WeighTransactionDto? SelectedTransaction
//    {
//        get => _selectedTransaction;
//        set
//        {
//            if (SetProperty(ref _selectedTransaction, value))
//            {
//                ReprintFirstWeightCommand.RaiseCanExecuteChanged();
//                ReprintFinalTicketCommand.RaiseCanExecuteChanged();
//            }
//        }
//    }

//    public bool IsBusy
//    {
//        get => _isBusy;
//        set
//        {
//            if (SetProperty(ref _isBusy, value))
//            {
//                SearchCommand.RaiseCanExecuteChanged();
//                ReprintFirstWeightCommand.RaiseCanExecuteChanged();
//                ReprintFinalTicketCommand.RaiseCanExecuteChanged();
//            }
//        }
//    }

//    public ObservableCollection<TransactionStatus> StatusList { get; } =
//        new(Enum.GetValues<TransactionStatus>());

//    public ObservableCollection<WeighTransactionDto> Transactions { get; } = new();

//    public AsyncRelayCommand SearchCommand { get; }
//    public AsyncRelayCommand ReprintFirstWeightCommand { get; }
//    public AsyncRelayCommand ReprintFinalTicketCommand { get; }

//    private bool CanReprint() => !IsBusy && SelectedTransaction is not null;

//    private async Task SearchAsync(CancellationToken cancellationToken)
//    {
//        try
//        {
//            IsBusy = true;
//            var results = await _transactionService.SearchAsync(VehicleNumber, SelectedStatus, cancellationToken);

//            Transactions.Clear();
//            foreach (var item in results)
//            {
//                Transactions.Add(item);
//            }
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogSafelyAsync(_exceptionLogger, ex, "Operator reprint search failed", nameof(SearchAsync));
//            if (!IsDisposed)
//                MessageBox.Show("Search failed. The error was logged.");
//        }
//        finally
//        {
//            IsBusy = false;
//        }
//    }

//    private async Task ReprintFirstAsync(CancellationToken cancellationToken)
//    {
//        await ReprintAsync(
//            "Operator first-weight reprint failed",
//            "First-weight slip queued for printing.",
//            token => _transactionService.ReprintFirstWeightAsync(SelectedTransaction!.TransactionNumber, token),
//            cancellationToken);
//    }

//    private async Task ReprintFinalAsync(CancellationToken cancellationToken)
//    {
//        await ReprintAsync(
//            "Operator final ticket reprint failed",
//            "Final ticket queued for printing.",
//            token => _transactionService.ReprintFinalTicketAsync(SelectedTransaction!.TransactionNumber, token),
//            cancellationToken);
//    }

//    private async Task ReprintAsync(
//        string logTitle,
//        string successMessage,
//        Func<CancellationToken, Task<Result>> operation,
//        CancellationToken cancellationToken)
//    {
//        if (SelectedTransaction is null)
//        {
//            MessageBox.Show("Select a transaction.");
//            return;
//        }

//        try
//        {
//            IsBusy = true;
//            var result = await operation(cancellationToken);

//            if (!result.IsSuccess)
//            {
//                if (!IsDisposed)
//                    MessageBox.Show(result.Error ?? "Unable to queue reprint.");
//                return;
//            }

//            if (!IsDisposed)
//                MessageBox.Show(successMessage);
//        }
//        catch (OperationCanceledException)
//        {
//        }
//        catch (Exception ex)
//        {
//            await LogSafelyAsync(_exceptionLogger, ex, logTitle, nameof(ReprintAsync));
//            if (!IsDisposed)
//                MessageBox.Show("Reprint failed. The error was logged.");
//        }
//        finally
//        {
//            IsBusy = false;
//        }
//    }

//    public override void Dispose()
//    {
//        if (IsDisposed)
//            return;

//        SearchCommand.Cancel();
//        ReprintFirstWeightCommand.Cancel();
//        ReprintFinalTicketCommand.Cancel();
//        base.Dispose();
//    }
//}
