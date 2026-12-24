using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Shared;

public sealed class ErpSyncMonitorViewModel : ViewModelBase, IAsyncInitializable
{
    private const int EmbeddedSuperAdminRoleId = -1;
    private const int SuperAdminRoleId = 1;

    private readonly IErpSyncQueueService _queueService;
    private readonly ErpQueueAttentionMonitor _attentionMonitor;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly IUserContext _userContext;
    private readonly GatePassJobAdminService _gatePassJobAdmin;

    private string _pendingRetryingChipText = "Pending/Retrying";
    private string _processingChipText = "Being sent";
    private string _needsReviewChipText = "Needs Review";
    private string _failedChipText = "Failed";
    private string _cancelledChipText = "Cancelled";
    private string _syncedChipText = "Synced";
    private string _lastSyncText = string.Empty;

    private bool _isBusy;
    private ErpSyncQueueItemRow? _selectedItem;
    private string _selectedStatus = "All";
    private string _searchText = string.Empty;
    private string _summaryText = string.Empty;
    private string _payloadPreview = string.Empty;
    private string _profilePreview = string.Empty;
    private string _responsePreview = string.Empty;

    public ObservableCollection<ErpSyncQueueItemRow> Items { get; } = new();
    public ObservableCollection<ErpSyncAttemptHistoryRow> Attempts { get; } = new();
    public IReadOnlyList<string> StatusOptions { get; } =
    [
        "All",
        nameof(ErpSyncStatus.Pending),
        nameof(ErpSyncStatus.Processing),
        nameof(ErpSyncStatus.Failed),
        nameof(ErpSyncStatus.PermanentlyFailed),
        nameof(ErpSyncStatus.NeedsReview),
        nameof(ErpSyncStatus.Cancelled),
        nameof(ErpSyncStatus.Succeeded)
    ];

    public ErpSyncMonitorViewModel(
        IErpSyncQueueService queueService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger,
        IUserContext userContext,
        ErpQueueAttentionMonitor attentionMonitor,
        GatePassJobAdminService gatePassJobAdmin)
    {
        _attentionMonitor = attentionMonitor;
        _queueService = queueService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;
        _userContext = userContext;
        _gatePassJobAdmin = gatePassJobAdmin;

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => !IsBusy && SelectedItem is not null && CanRetrySelected);
        CancelCommand = new AsyncRelayCommand(CancelAsync, () => !IsBusy && SelectedItem is not null && CanCancelSelected);
        RegenerateCommand = new AsyncRelayCommand(RegenerateAsync, () => !IsBusy && SelectedItem is not null && CanRegenerateSelected);
        ConfirmRecordCommand = new AsyncRelayCommand(ConfirmRecordAsync, () => !IsBusy && CanConfirmSelected);
        RebuildCommand = new AsyncRelayCommand(RebuildAsync, () => !IsBusy && CanRebuildSelected);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
                RaiseCommandStates();
        }
    }

    public ErpSyncQueueItemRow? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                RaiseSelectionProperties();
                _ = LoadDetailAsync();
            }
        }
    }

    public string SelectedStatus
    {
        get => _selectedStatus;
        set => SetProperty(ref _selectedStatus, value);
    }

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        set => SetProperty(ref _summaryText, value);
    }

    public string PayloadPreview
    {
        get => _payloadPreview;
        set => SetProperty(ref _payloadPreview, value);
    }

    public string ProfilePreview
    {
        get => _profilePreview;
        set => SetProperty(ref _profilePreview, value);
    }

    public string ResponsePreview
    {
        get => _responsePreview;
        set => SetProperty(ref _responsePreview, value);
    }

    // Counts shown in the status chips (friendly labels: Pending/Processing/Failed-retrying all read "Pending/Retrying").
    public string PendingRetryingChipText { get => _pendingRetryingChipText; private set => SetProperty(ref _pendingRetryingChipText, value); }
    public string ProcessingChipText { get => _processingChipText; private set => SetProperty(ref _processingChipText, value); }
    public string NeedsReviewChipText { get => _needsReviewChipText; private set => SetProperty(ref _needsReviewChipText, value); }
    public string FailedChipText { get => _failedChipText; private set => SetProperty(ref _failedChipText, value); }
    public string CancelledChipText { get => _cancelledChipText; private set => SetProperty(ref _cancelledChipText, value); }
    public string SyncedChipText { get => _syncedChipText; private set => SetProperty(ref _syncedChipText, value); }
    public string LastSyncText { get => _lastSyncText; private set => SetProperty(ref _lastSyncText, value); }

    private bool IsSuperAdmin => _userContext.GetCurrentUser().RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId;

    public bool CanRegenerate => IsSuperAdmin;
    public bool CanRetrySelected => SelectedItem?.Status is ErpSyncStatus.Failed or ErpSyncStatus.PermanentlyFailed;
    public bool CanCancelSelected => SelectedItem?.Status is ErpSyncStatus.Pending or ErpSyncStatus.Failed;

    // Gate Pass jobs are rebuilt with "Rebuild with current mapping", not from a legacy profile snapshot.
    public bool CanRegenerateSelected =>
        CanRegenerate && SelectedItem is { IsGatePass: false, Status: not ErpSyncStatus.Succeeded and not ErpSyncStatus.Processing };

    /// <summary>The Super-Admin-only Gate Pass recovery buttons are shown only for a selected Gate Pass item.</summary>
    public bool ShowGatePassActions => IsSuperAdmin && SelectedItem is { IsGatePass: true };

    public bool CanConfirmSelected =>
        ShowGatePassActions &&
        SelectedItem is { Status: ErpSyncStatus.NeedsReview or ErpSyncStatus.PermanentlyFailed or ErpSyncStatus.Failed };

    public bool CanRebuildSelected =>
        ShowGatePassActions &&
        SelectedItem is { Status: not ErpSyncStatus.Succeeded and not ErpSyncStatus.Processing and not ErpSyncStatus.Cancelled };

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand RetryCommand { get; }
    public AsyncRelayCommand CancelCommand { get; }
    public AsyncRelayCommand RegenerateCommand { get; }
    public AsyncRelayCommand ConfirmRecordCommand { get; }
    public AsyncRelayCommand RebuildCommand { get; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => RefreshAsync(cancellationToken);

    private async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            Items.Clear();
            Attempts.Clear();
            PayloadPreview = string.Empty;
            ProfilePreview = string.Empty;
            ResponsePreview = string.Empty;

            var summaryResult = await _queueService.GetSummaryAsync(cancellationToken);
            if (summaryResult.IsSuccess && summaryResult.Value is not null)
            {
                SummaryText = BuildSummary(summaryResult.Value);
                ApplySummary(summaryResult.Value);
                await RefreshLastSyncAsync(summaryResult.Value, cancellationToken);
            }

            var result = await _queueService.SearchAsync(new ErpSyncQueueFilter
            {
                Status = ParseStatus(SelectedStatus),
                SearchText = SearchText,
                PageNumber = 1,
                PageSize = 100
            }, cancellationToken);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP sync items could not be loaded.");
                return;
            }

            foreach (var item in result.Value.Items)
                Items.Add(ErpSyncQueueItemRow.FromDto(item));

            // Retry, cancel and regenerate all refresh the list afterwards; keep the header badge in step.
            _attentionMonitor.NotifyQueueChanged();
        }, "ERP sync monitor refresh failed", "ErpSyncMonitorViewModel.RefreshAsync");
    }

    private async Task LoadDetailAsync()
    {
        if (SelectedItem is null)
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _queueService.GetDetailAsync(SelectedItem.Id, DisposalToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP sync details could not be loaded.");
                return;
            }

            Attempts.Clear();
            foreach (var attempt in result.Value.Attempts)
                Attempts.Add(ErpSyncAttemptHistoryRow.FromDto(attempt));

            PayloadPreview = result.Value.PayloadSnapshot;
            ProfilePreview = result.Value.ProfileSnapshotJson;
            ResponsePreview = result.Value.LastResponseSnapshot ?? string.Empty;
        }, "ERP sync detail load failed", "ErpSyncMonitorViewModel.LoadDetailAsync");
    }

    private async Task RetryAsync(CancellationToken cancellationToken)
    {
        if (SelectedItem is null)
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _queueService.RetryAsync(SelectedItem.Id, cancellationToken);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "ERP sync item could not be retried.");
                return;
            }

            _dialogService.ShowInfo("ERP sync item queued for retry.");
            await RefreshAsync(cancellationToken);
        }, "ERP sync retry failed", "ErpSyncMonitorViewModel.RetryAsync");
    }

    private async Task CancelAsync(CancellationToken cancellationToken)
    {
        if (SelectedItem is null)
            return;

        if (!_dialogService.Confirm("Cancel this pending ERP sync item?", "ERP Sync Monitor"))
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _queueService.CancelAsync(SelectedItem.Id, cancellationToken);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "ERP sync item could not be cancelled.");
                return;
            }

            _dialogService.ShowInfo("ERP sync item cancelled.");
            await RefreshAsync(cancellationToken);
        }, "ERP sync cancel failed", "ErpSyncMonitorViewModel.CancelAsync");
    }

    private async Task RegenerateAsync(CancellationToken cancellationToken)
    {
        if (SelectedItem is null)
            return;

        if (!_dialogService.Confirm("Regenerate the payload from the stored transaction snapshot and original ERP profile?", "ERP Sync Monitor"))
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _queueService.RegenerateAsync(SelectedItem.Id, cancellationToken);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "ERP sync payload could not be regenerated.");
                return;
            }

            _dialogService.ShowInfo("ERP sync payload regenerated and queued.");
            await RefreshAsync(cancellationToken);
        }, "ERP sync regenerate failed", "ErpSyncMonitorViewModel.RegenerateAsync");
    }

    private async Task ConfirmRecordAsync(CancellationToken cancellationToken)
    {
        var item = SelectedItem;
        if (item is null || !item.IsGatePass)
            return;

        var record = _dialogService.PromptText(
            $"Enter the ERP record number that the ERP shows for the {item.OperationText.ToLowerInvariant()} weight of ticket {item.TransactionNumber}. " +
            "Check it in the ERP first; nothing is sent to the ERP.",
            "Confirm ERP record",
            item.ExternalRecordId);

        if (string.IsNullOrWhiteSpace(record))
            return;

        if (!_dialogService.Confirm(
                $"Mark this weight as delivered under ERP record '{record}'? The item becomes Synced without sending anything.",
                "ERP Sync Monitor"))
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _gatePassJobAdmin.ConfirmDeliveredAsync(item.Id, record, cancellationToken);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "The ERP record could not be confirmed.");
                return;
            }

            _dialogService.ShowInfo("The ERP record was confirmed and the item is now Synced.");
            await RefreshAsync(cancellationToken);
        }, "ERP Gate Pass confirm failed", "ErpSyncMonitorViewModel.ConfirmRecordAsync");
    }

    private async Task RebuildAsync(CancellationToken cancellationToken)
    {
        var item = SelectedItem;
        if (item is null || !item.IsGatePass)
            return;

        if (!_dialogService.Confirm(
                "Rebuild the request of this item with the current mapping and queue it again? The weights are not changed.",
                "ERP Sync Monitor"))
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _gatePassJobAdmin.RebuildWithCurrentMappingAsync(item.Id, cancellationToken);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "The item could not be rebuilt.");
                return;
            }

            _dialogService.ShowInfo("The item was rebuilt with the current mapping and queued again.");
            await RefreshAsync(cancellationToken);
        }, "ERP Gate Pass rebuild failed", "ErpSyncMonitorViewModel.RebuildAsync");
    }

    private void ApplySummary(ErpSyncQueueSummaryDto summary)
    {
        PendingRetryingChipText = $"Pending/Retrying {summary.PendingCount + summary.ProcessingCount + summary.FailedCount}";
        ProcessingChipText = $"Being sent {summary.ProcessingCount}";
        NeedsReviewChipText = $"Needs Review {summary.NeedsReviewCount}";
        FailedChipText = $"Failed {summary.PermanentlyFailedCount}";
        CancelledChipText = $"Cancelled {summary.CancelledCount}";
        SyncedChipText = $"Synced {summary.SucceededCount}";
    }

    private async Task RefreshLastSyncAsync(ErpSyncQueueSummaryDto summary, CancellationToken cancellationToken)
    {
        if (summary.SucceededCount <= 0)
        {
            LastSyncText = "Last synchronization: none yet";
            return;
        }

        var recent = await _queueService.SearchAsync(new ErpSyncQueueFilter
        {
            Status = ErpSyncStatus.Succeeded,
            PageNumber = 1,
            PageSize = 20
        }, cancellationToken);

        var last = recent.IsSuccess && recent.Value is not null
            ? recent.Value.Items.Where(x => x.CompletedAtUtc.HasValue).Select(x => x.CompletedAtUtc!.Value).DefaultIfEmpty().Max()
            : default;

        LastSyncText = last == default
            ? "Last synchronization: unknown"
            : $"Last synchronization: {DateTime.SpecifyKind(last, DateTimeKind.Utc).ToLocalTime():yyyy-MM-dd HH:mm:ss}";
    }

    private async Task ExecuteAsync(Func<Task> action, string logTitle, string source)
    {
        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, logTitle, source, cancellationToken: DisposalToken);
            _dialogService.ShowError("ERP sync monitor action failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RaiseCommandStates()
    {
        RefreshCommand.RaiseCanExecuteChanged();
        RetryCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        RegenerateCommand.RaiseCanExecuteChanged();
        ConfirmRecordCommand.RaiseCanExecuteChanged();
        RebuildCommand.RaiseCanExecuteChanged();
    }

    private void RaiseSelectionProperties()
    {
        OnPropertyChanged(nameof(CanRetrySelected));
        OnPropertyChanged(nameof(CanCancelSelected));
        OnPropertyChanged(nameof(CanRegenerateSelected));
        OnPropertyChanged(nameof(ShowGatePassActions));
        OnPropertyChanged(nameof(CanConfirmSelected));
        OnPropertyChanged(nameof(CanRebuildSelected));
        RaiseCommandStates();
    }

    private static ErpSyncStatus? ParseStatus(string value)
    {
        return Enum.TryParse<ErpSyncStatus>(value, out var status) ? status : null;
    }

    private static string BuildSummary(ErpSyncQueueSummaryDto summary)
    {
        var pendingRetrying = summary.PendingCount + summary.ProcessingCount + summary.FailedCount;
        return $"Pending/Retrying {pendingRetrying} | Synced {summary.SucceededCount} | Failed {summary.PermanentlyFailedCount} | Needs Review {summary.NeedsReviewCount} | Cancelled {summary.CancelledCount}";
    }
}

public sealed class ErpSyncQueueItemRow
{
    public long Id { get; init; }
    public long WeighTransactionId { get; init; }
    public string TransactionNumber { get; init; } = string.Empty;
    public ErpSyncStatus Status { get; init; }
    public int AttemptCount { get; init; }
    public int MaxAttemptCount { get; init; }
    public int ManualRetryCount { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? NextAttemptAtUtc { get; init; }
    public DateTime? LastAttemptAtUtc { get; init; }
    public int? LastStatusCode { get; init; }
    public string? LastErrorMessage { get; init; }
    public string ExternalReference { get; init; } = string.Empty;
    public string PayloadHash { get; init; } = string.Empty;

    // Gate Pass jobs (Operation is Legacy for the older completed-transaction rows).
    public ErpSyncOperationType OperationType { get; init; }
    public string? GatePassNumber { get; init; }
    public string? ExternalRecordId { get; init; }
    public int? ConfigVersion { get; init; }

    public string AttemptsText => $"{AttemptCount}/{MaxAttemptCount}";

    public bool IsGatePass => OperationType is ErpSyncOperationType.GatePassGross or ErpSyncOperationType.GatePassTare;

    public string OperationText => OperationType switch
    {
        ErpSyncOperationType.GatePassGross => "Gross",
        ErpSyncOperationType.GatePassTare => "Tare",
        _ => "Legacy"
    };

    public string StatusLabel => LabelFor(Status);
    public string GatePassText => GatePassNumber ?? string.Empty;
    public string ErpRecordText => ExternalRecordId ?? string.Empty;
    public string MappingVersionText => IsGatePass && ConfigVersion.HasValue ? $"v{ConfigVersion.Value}" : string.Empty;

    /// <summary>Pending, Processing and Failed (which is retried) all read "Pending/Retrying".</summary>
    public static string LabelFor(ErpSyncStatus status) => status switch
    {
        ErpSyncStatus.Pending or ErpSyncStatus.Processing or ErpSyncStatus.Failed => "Pending/Retrying",
        ErpSyncStatus.Succeeded => "Synced",
        ErpSyncStatus.PermanentlyFailed => "Failed",
        ErpSyncStatus.NeedsReview => "Needs Review",
        ErpSyncStatus.Cancelled => "Cancelled",
        _ => status.ToString()
    };

    public static ErpSyncQueueItemRow FromDto(ErpSyncQueueItemDto dto)
    {
        return new ErpSyncQueueItemRow
        {
            Id = dto.Id,
            WeighTransactionId = dto.WeighTransactionId,
            TransactionNumber = dto.TransactionNumber,
            Status = dto.Status,
            AttemptCount = dto.AttemptCount,
            MaxAttemptCount = dto.MaxAttemptCount,
            ManualRetryCount = dto.ManualRetryCount,
            CreatedAtUtc = dto.CreatedAtUtc,
            NextAttemptAtUtc = dto.NextAttemptAtUtc,
            LastAttemptAtUtc = dto.LastAttemptAtUtc,
            LastStatusCode = dto.LastStatusCode,
            LastErrorMessage = dto.LastErrorMessage,
            ExternalReference = dto.ExternalReference,
            PayloadHash = dto.PayloadHash,
            OperationType = dto.OperationType,
            GatePassNumber = dto.GatePassNumber,
            ExternalRecordId = dto.ExternalRecordId,
            ConfigVersion = dto.ConfigVersion
        };
    }
}

public sealed class ErpSyncAttemptHistoryRow
{
    public int AttemptNumber { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public long? DurationMilliseconds { get; init; }
    public int? StatusCode { get; init; }
    public bool WasSuccessful { get; init; }
    public string? ErrorType { get; init; }
    public string? ErrorMessage { get; init; }

    public static ErpSyncAttemptHistoryRow FromDto(ErpSyncAttemptHistoryDto dto)
    {
        return new ErpSyncAttemptHistoryRow
        {
            AttemptNumber = dto.AttemptNumber,
            StartedAtUtc = dto.StartedAtUtc,
            CompletedAtUtc = dto.CompletedAtUtc,
            DurationMilliseconds = dto.DurationMilliseconds,
            StatusCode = dto.StatusCode,
            WasSuccessful = dto.WasSuccessful,
            ErrorType = dto.ErrorType,
            ErrorMessage = dto.ErrorMessage
        };
    }
}
