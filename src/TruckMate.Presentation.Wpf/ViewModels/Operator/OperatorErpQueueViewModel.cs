using System.Collections.ObjectModel;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

public sealed class OperatorErpQueueViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly IErpSyncQueueService _queueService;
    private readonly ErpQueueAttentionMonitor _attentionMonitor;
    private ErpOperationalQueueItemDto? _selectedItem;
    private bool _isBusy;
    private string _statusMessage = string.Empty;

    public OperatorErpQueueViewModel(IErpSyncQueueService queueService, ErpQueueAttentionMonitor attentionMonitor)
    {
        _queueService = queueService;
        _attentionMonitor = attentionMonitor;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => !IsBusy && CanRetry);
        RetryAllCommand = new AsyncRelayCommand(RetryAllAsync, () => !IsBusy);
    }

    public ObservableCollection<ErpOperationalQueueItemDto> Items { get; } = new();
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand RetryCommand { get; }

    /// <summary>Requeues every Failed/PermanentlyFailed item. The background worker performs the sending.</summary>
    public AsyncRelayCommand RetryAllCommand { get; }

    public ErpOperationalQueueItemDto? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                OnPropertyChanged(nameof(CanRetry));
                RetryCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanRetry => SelectedItem?.Status is ErpSyncStatus.Pending or ErpSyncStatus.Failed or ErpSyncStatus.PermanentlyFailed;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                RetryCommand.RaiseCanExecuteChanged();
                RetryAllCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => RefreshAsync(cancellationToken);

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var result = await _queueService.SearchOperationalAsync(1, 100, cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusMessage = result.Error ?? "ERP delivery status could not be loaded.";
                return;
            }
            Items.Clear();
            foreach (var item in result.Value.Items)
                Items.Add(item);
            StatusMessage = $"{result.Value.TotalCount:N0} unsent transactions. Showing the latest {Items.Count:N0}.";
            _attentionMonitor.NotifyQueueChanged();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            StatusMessage = "ERP delivery status could not be loaded. Try Refresh.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RetryAsync(CancellationToken cancellationToken)
    {
        if (!CanRetry || IsBusy || SelectedItem is null) return;
        var id = SelectedItem.Id;
        IsBusy = true;
        try
        {
            var result = await _queueService.RetryAsync(id, cancellationToken);
            StatusMessage = result.IsSuccess
                ? "Transaction queued. ERP delivery will run in the background."
                : result.Error ?? "Transaction could not be queued.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            StatusMessage = "Transaction could not be queued. Refresh and try again.";
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync(cancellationToken);
    }

    private async Task RetryAllAsync(CancellationToken cancellationToken)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var result = await _queueService.RetryAllEligibleAsync(cancellationToken);
            StatusMessage = !result.IsSuccess
                ? result.Error ?? "Transactions could not be queued."
                : result.Value == 0
                    ? "No failed transactions need to be retried."
                    : $"{result.Value:N0} transactions queued. ERP delivery will run in the background.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            StatusMessage = "Transactions could not be queued. Refresh and try again.";
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync(cancellationToken);
    }
}
