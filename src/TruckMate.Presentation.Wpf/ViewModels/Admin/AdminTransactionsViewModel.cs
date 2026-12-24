using System.Collections.ObjectModel;
using System.Windows;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminTransactionsViewModel : ViewModelBase
{
    private readonly TransactionApplicationService _transactionService;
    private readonly IExceptionLogger _exceptionLogger;

    private string _vehicleNumber = string.Empty;
    private TransactionStatus? _selectedStatus;
    private WeighTransactionDto? _selectedTransaction;
    private bool _isBusy;

    public AdminTransactionsViewModel(
        TransactionApplicationService transactionService,
        IExceptionLogger exceptionLogger)
    {
        _transactionService = transactionService;
        _exceptionLogger = exceptionLogger;

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy);
        CancelCommand = new AsyncRelayCommand(CancelAsync, CanActOnSelection);
        ReprintFirstWeightCommand = new AsyncRelayCommand(ReprintFirstWeightAsync, CanActOnSelection);
        ReprintFinalTicketCommand = new AsyncRelayCommand(ReprintFinalTicketAsync, CanActOnSelection);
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
                RaiseSelectionCommands();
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
                RaiseSelectionCommands();
            }
        }
    }

    public ObservableCollection<TransactionStatus> StatusList { get; } =
        new(Enum.GetValues<TransactionStatus>());

    public ObservableCollection<WeighTransactionDto> Transactions { get; } = new();

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand CancelCommand { get; }
    public AsyncRelayCommand ReprintFirstWeightCommand { get; }
    public AsyncRelayCommand ReprintFinalTicketCommand { get; }

    private bool CanActOnSelection() => !IsBusy && SelectedTransaction is not null;

    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        try
        {
            IsBusy = true;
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
            await LogSafelyAsync(_exceptionLogger, ex, "Admin transaction search failed", nameof(SearchAsync));
            if (!IsDisposed)
                MessageBox.Show("Search failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CancelAsync(CancellationToken cancellationToken)
    {
        if (SelectedTransaction is null)
        {
            MessageBox.Show("Select a transaction.");
            return;
        }

        if (SelectedTransaction.Status != TransactionStatus.Pending)
        {
            MessageBox.Show("Only first-weight (pending) transactions can be cancelled.");
            return;
        }

        var confirm = MessageBox.Show(
            "Cancel this first-weight transaction?",
            "Confirm",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        try
        {
            IsBusy = true;
            var result = await _transactionService.CancelTransactionAsync(
                new CancelTransactionCommand
                {
                    TransactionNumber = SelectedTransaction.TransactionNumber,
                    Reason = "Cancelled by Admin"
                },
                cancellationToken);

            if (!result.IsSuccess)
            {
                if (!IsDisposed)
                    MessageBox.Show(result.Error ?? "Unable to cancel transaction.");
                return;
            }

            if (!IsDisposed)
                MessageBox.Show("Cancelled successfully.");

            await SearchAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Admin transaction cancel failed", nameof(CancelAsync));
            if (!IsDisposed)
                MessageBox.Show("Cancel failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReprintFirstWeightAsync(CancellationToken cancellationToken)
    {
        await ReprintAsync(
            "Admin first-weight reprint failed",
            "First-weight slip queued for printing.",
            token => _transactionService.ReprintFirstWeightAsync(SelectedTransaction!.TransactionNumber, token),
            cancellationToken);
    }

    private async Task ReprintFinalTicketAsync(CancellationToken cancellationToken)
    {
        if (SelectedTransaction?.Status != TransactionStatus.Completed)
        {
            MessageBox.Show("Final ticket can be reprinted only for completed transactions.");
            return;
        }

        await ReprintAsync(
            "Admin final ticket reprint failed",
            "Final ticket queued for printing.",
            token => _transactionService.ReprintFinalTicketAsync(SelectedTransaction!.TransactionNumber, token),
            cancellationToken);
    }

    private async Task ReprintAsync(
        string logTitle,
        string successMessage,
        Func<CancellationToken, Task<Result>> operation,
        CancellationToken cancellationToken)
    {
        if (SelectedTransaction is null)
        {
            MessageBox.Show("Select a transaction.");
            return;
        }

        try
        {
            IsBusy = true;
            var result = await operation(cancellationToken);

            if (!result.IsSuccess)
            {
                if (!IsDisposed)
                    MessageBox.Show(result.Error ?? "Unable to queue reprint.");
                return;
            }

            if (!IsDisposed)
                MessageBox.Show(successMessage);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, logTitle, nameof(ReprintAsync));
            if (!IsDisposed)
                MessageBox.Show("Reprint failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RaiseSelectionCommands()
    {
        CancelCommand.RaiseCanExecuteChanged();
        ReprintFirstWeightCommand.RaiseCanExecuteChanged();
        ReprintFinalTicketCommand.RaiseCanExecuteChanged();
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        SearchCommand.Cancel();
        CancelCommand.Cancel();
        ReprintFirstWeightCommand.Cancel();
        ReprintFinalTicketCommand.Cancel();
        base.Dispose();
    }
}
