using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Shared;

public sealed class ErpMasterDataSyncViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly IErpMasterDataSyncService _syncService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private bool _isBusy;
    private long? _currentSyncRunId;
    private ErpMasterDataType _currentType = ErpMasterDataType.Supplier;
    private string _summaryText = string.Empty;
    private string _detailsText = string.Empty;
    private ErpMasterDataSyncHistoryRow? _selectedHistory;
    private bool _isCurrentPreviewCommitEligible;

    public ObservableCollection<ErpMasterDataPreviewItemRow> PreviewItems { get; } = new();
    public ObservableCollection<ErpMasterDataSyncHistoryRow> HistoryItems { get; } = new();
    public IReadOnlyList<ErpMasterDataConflictResolution> ResolutionOptions { get; } =
    [
        ErpMasterDataConflictResolution.Unresolved,
        ErpMasterDataConflictResolution.KeepLocalAndSkipErp,
        ErpMasterDataConflictResolution.ConvertLocalToErpManaged
    ];

    public ErpMasterDataSyncViewModel(
        IErpMasterDataSyncService syncService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _syncService = syncService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        PreviewSuppliersCommand = new AsyncRelayCommand(() => PreviewAsync(ErpMasterDataType.Supplier), () => !IsBusy);
        PreviewMaterialsCommand = new AsyncRelayCommand(() => PreviewAsync(ErpMasterDataType.Material), () => !IsBusy);
        CommitCommand = new AsyncRelayCommand(CommitAsync, () => !IsBusy && CanCommit);
        CancelPreviewCommand = new AsyncRelayCommand(CancelPreviewAsync, () => !IsBusy && CurrentSyncRunId.HasValue);
        RefreshHistoryCommand = new AsyncRelayCommand(RefreshHistoryAsync, () => !IsBusy);
        ViewDetailsCommand = new AsyncRelayCommand(ViewDetailsAsync, () => !IsBusy && SelectedHistory is not null);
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

    public long? CurrentSyncRunId
    {
        get => _currentSyncRunId;
        set
        {
            if (SetProperty(ref _currentSyncRunId, value))
                RaiseCommandStates();
        }
    }

    public ErpMasterDataType CurrentType
    {
        get => _currentType;
        set => SetProperty(ref _currentType, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        set => SetProperty(ref _summaryText, value);
    }

    public string DetailsText
    {
        get => _detailsText;
        set => SetProperty(ref _detailsText, value);
    }

    public ErpMasterDataSyncHistoryRow? SelectedHistory
    {
        get => _selectedHistory;
        set
        {
            if (SetProperty(ref _selectedHistory, value))
                ViewDetailsCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasUnresolvedConflicts => PreviewItems.Any(x =>
        x.HasConflict && x.Resolution == ErpMasterDataConflictResolution.Unresolved);
    public bool HasImportableRecords => PreviewItems.Any(x => x.IsImportable);
    public bool CanCommit => _isCurrentPreviewCommitEligible &&
                             CurrentSyncRunId.HasValue &&
                             HasImportableRecords &&
                             !HasUnresolvedConflicts;

    public AsyncRelayCommand PreviewSuppliersCommand { get; }
    public AsyncRelayCommand PreviewMaterialsCommand { get; }
    public AsyncRelayCommand CommitCommand { get; }
    public AsyncRelayCommand CancelPreviewCommand { get; }
    public AsyncRelayCommand RefreshHistoryCommand { get; }
    public AsyncRelayCommand ViewDetailsCommand { get; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => RefreshHistoryAsync();

    private async Task PreviewAsync(ErpMasterDataType type)
    {
        await ExecuteAsync(async () =>
        {
            CurrentType = type;
            var result = await _syncService.PreviewAsync(type, DisposalToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP preview failed.");
                return;
            }

            await ApplyPreviewAsync(result.Value, isCurrentPreview: true);
            await RefreshHistoryAsync();
        }, "ERP master-data preview failed", nameof(PreviewAsync));
    }

    private async Task CommitAsync()
    {
        if (HasUnresolvedConflicts)
        {
            _dialogService.ShowWarning("Resolve all conflicts before importing.");
            return;
        }

        if (!CurrentSyncRunId.HasValue)
            return;

        if (!_dialogService.Confirm("Import the reviewed ERP master-data changes now?", "Confirm ERP Import"))
            return;

        await ExecuteAsync(async () =>
        {
            var resolutions = PreviewItems
                .Where(x => x.HasConflict && !string.IsNullOrWhiteSpace(x.NormalizedCode))
                .Select(x => new ErpMasterDataConflictResolutionDto
                {
                    NormalizedCode = x.NormalizedCode,
                    Resolution = x.Resolution
                })
                .ToList();

            var result = await _syncService.CommitAsync(new ErpMasterDataSyncRequest
            {
                MasterDataType = CurrentType,
                PreviewSyncRunId = CurrentSyncRunId.Value,
                ConflictResolutions = resolutions
            }, DisposalToken);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP import failed.");
                return;
            }

            var importedCount = result.Value.InsertedCount +
                                result.Value.UpdatedCount +
                                result.Value.DeactivatedCount +
                                result.Value.ReactivatedCount;
            var completionMessage = BuildCompletionMessage(result.Value, importedCount);
            SummaryText = completionMessage;
            CurrentSyncRunId = null;
            _isCurrentPreviewCommitEligible = false;
            await RefreshHistoryAsync();
            if (result.Value.Status == ErpMasterDataSyncStatus.CompletedWithWarnings)
                _dialogService.ShowWarning(completionMessage);
            else
                _dialogService.ShowInfo(completionMessage);
        }, "ERP master-data import failed", nameof(CommitAsync));
    }

    private async Task CancelPreviewAsync()
    {
        if (!CurrentSyncRunId.HasValue)
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _syncService.CancelPreviewAsync(CurrentSyncRunId.Value, DisposalToken);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Preview could not be cancelled.");
                return;
            }

            CurrentSyncRunId = null;
            PreviewItems.Clear();
            SummaryText = "Preview cancelled.";
            await RefreshHistoryAsync();
        }, "ERP preview cancellation failed", nameof(CancelPreviewAsync));
    }

    private async Task RefreshHistoryAsync()
    {
        var result = await _syncService.GetHistoryAsync(null, null, null, DisposalToken);
        if (!result.IsSuccess || result.Value is null)
            return;

        HistoryItems.Clear();
        foreach (var item in result.Value)
            HistoryItems.Add(ErpMasterDataSyncHistoryRow.FromDto(item));
    }

    private async Task ViewDetailsAsync()
    {
        if (SelectedHistory is null)
            return;

        await ExecuteAsync(async () =>
        {
            var result = await _syncService.GetRunDetailsAsync(SelectedHistory.SyncRunId, DisposalToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Run details could not be loaded.");
                return;
            }

            await ApplyPreviewAsync(result.Value, isCurrentPreview: false);
        }, "ERP run details load failed", nameof(ViewDetailsAsync));
    }

    private const int PreviewRowBatchSize = 250;

    private async Task ApplyPreviewAsync(ErpMasterDataPreviewResultDto result, bool isCurrentPreview)
    {
        _isCurrentPreviewCommitEligible = isCurrentPreview;
        CurrentSyncRunId = isCurrentPreview ? result.SyncRunId : null;
        CurrentType = result.MasterDataType;
        PreviewItems.Clear();

        // Building thousands of row view models is pure CPU work (no UI objects): do it off the UI thread, then add the
        // rows to the bound collection in batches, yielding to the dispatcher between batches so the window stays responsive.
        var rows = await Task.Run(() => result.Items.Select(ErpMasterDataPreviewItemRow.FromDto).ToList());
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            row.ResolutionChanged += (_, _) => RaiseConflictState();
            PreviewItems.Add(row);

            if ((index + 1) % PreviewRowBatchSize == 0)
                await Task.Yield();
        }

        SummaryText = $"Run {result.SyncRunId}: received {result.ReceivedCount}, new {result.InsertCount}, updates {result.UpdateCount}, inactive {result.DeactivateCount}, conflicts {result.ConflictCount}, invalid {result.InvalidCount}, skipped {result.SkipCount}.";
        DetailsText = result.SafeRawResponsePreview ?? string.Empty;
        RaiseConflictState();
    }

    private static string BuildCompletionMessage(ErpMasterDataSyncResultDto result, int importedCount)
    {
        if (result.Status != ErpMasterDataSyncStatus.CompletedWithWarnings)
            return $"{result.MasterDataType} synchronization completed. {importedCount:N0} records were imported.";

        var details = new List<string>();
        if (result.InvalidCount > 0)
            details.Add($"{result.InvalidCount:N0} invalid ERP records were skipped");
        if (result.SkippedCount > 0)
            details.Add($"{result.SkippedCount:N0} ERP records required no change");

        var suffix = details.Count == 0 ? "warnings were recorded" : string.Join(" and ", details);
        return $"{result.MasterDataType} synchronization completed with warnings. {importedCount:N0} records were imported and {suffix}.";
    }

    private async Task ExecuteAsync(Func<Task> action, string title, string source)
    {
        try
        {
            IsBusy = true;
            await action();
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, title, source, cancellationToken: DisposalToken);
            _dialogService.ShowError("ERP sync action failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RaiseConflictState()
    {
        OnPropertyChanged(nameof(HasUnresolvedConflicts));
        OnPropertyChanged(nameof(HasImportableRecords));
        OnPropertyChanged(nameof(CanCommit));
        CommitCommand.RaiseCanExecuteChanged();
    }

    private void RaiseCommandStates()
    {
        PreviewSuppliersCommand.RaiseCanExecuteChanged();
        PreviewMaterialsCommand.RaiseCanExecuteChanged();
        CommitCommand.RaiseCanExecuteChanged();
        CancelPreviewCommand.RaiseCanExecuteChanged();
        RefreshHistoryCommand.RaiseCanExecuteChanged();
        ViewDetailsCommand.RaiseCanExecuteChanged();
    }
}

public sealed class ErpMasterDataPreviewItemRow : ViewModelBase
{
    private ErpMasterDataConflictResolution _resolution;

    public event EventHandler? ResolutionChanged;

    public int SourceIndex { get; init; }
    public string? ExternalId { get; init; }
    public string? Code { get; init; }
    public string NormalizedCode => string.IsNullOrWhiteSpace(Code) ? string.Empty : Code.Trim().ToUpperInvariant();
    public string? Name { get; init; }
    public string? MaterialType { get; init; }
    public bool? IsActive { get; init; }
    public ErpMasterDataItemAction ProposedAction { get; init; }
    public string? ExistingName { get; init; }
    public MasterDataSource? ExistingSource { get; init; }
    public string? Reason { get; init; }
    public bool HasConflict { get; init; }
    public bool CanImport { get; init; }
    public bool IsConflictResolutionVisible => HasConflict || ProposedAction == ErpMasterDataItemAction.Conflict;
    public bool IsImportable => CanImport ||
                                (HasConflict && Resolution == ErpMasterDataConflictResolution.ConvertLocalToErpManaged);

    public ErpMasterDataConflictResolution Resolution
    {
        get => _resolution;
        set
        {
            if (SetProperty(ref _resolution, value))
            {
                OnPropertyChanged(nameof(IsImportable));
                ResolutionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public static ErpMasterDataPreviewItemRow FromDto(ErpMasterDataPreviewItemDto dto)
    {
        return new ErpMasterDataPreviewItemRow
        {
            SourceIndex = dto.SourceIndex,
            ExternalId = dto.ExternalId,
            Code = dto.Code,
            Name = dto.Name,
            MaterialType = dto.MaterialType,
            IsActive = dto.IsActive,
            ProposedAction = dto.ProposedAction,
            ExistingName = dto.ExistingName,
            ExistingSource = dto.ExistingSource,
            Reason = dto.Reason,
            HasConflict = dto.HasConflict,
            CanImport = dto.CanImport,
            Resolution = dto.HasConflict
                ? ErpMasterDataConflictResolution.Unresolved
                : ErpMasterDataConflictResolution.KeepLocalAndSkipErp
        };
    }
}

public sealed class ErpMasterDataSyncHistoryRow
{
    public long SyncRunId { get; init; }
    public ErpMasterDataType MasterDataType { get; init; }
    public ErpMasterDataSyncStatus Status { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public string StartedBy { get; init; } = string.Empty;
    public int ReceivedCount { get; init; }
    public int InsertedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int DeactivatedCount { get; init; }
    public int ReactivatedCount { get; init; }
    public int ConflictCount { get; init; }
    public int InvalidCount { get; init; }
    public int SkippedCount { get; init; }
    public long? DurationMilliseconds { get; init; }
    public string? ErrorSummary { get; init; }

    public static ErpMasterDataSyncHistoryRow FromDto(ErpMasterDataSyncHistoryDto dto)
    {
        return new ErpMasterDataSyncHistoryRow
        {
            SyncRunId = dto.SyncRunId,
            MasterDataType = dto.MasterDataType,
            Status = dto.Status,
            StartedAtUtc = dto.StartedAtUtc,
            CompletedAtUtc = dto.CompletedAtUtc,
            StartedBy = dto.StartedBy,
            ReceivedCount = dto.ReceivedCount,
            InsertedCount = dto.InsertedCount,
            UpdatedCount = dto.UpdatedCount,
            DeactivatedCount = dto.DeactivatedCount,
            ReactivatedCount = dto.ReactivatedCount,
            ConflictCount = dto.ConflictCount,
            InvalidCount = dto.InvalidCount,
            SkippedCount = dto.SkippedCount,
            DurationMilliseconds = dto.DurationMilliseconds,
            ErrorSummary = dto.ErrorSummary
        };
    }
}
