using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.System;
using TruckMate.Application.Features.System.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class BugReportsViewModel : ViewModelBase
{
    private readonly BugReportService _service;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private ObservableCollection<BugReportDto> _items = new();
    private BugReportDto? _selectedItem;
    private BugReportStatus? _selectedStatus;
    private int? _reportedByUserId;
    private string? _notes;
    private BugReportStatus _newStatus = BugReportStatus.Investigating;
    private bool _isBusy;

    public ObservableCollection<BugReportDto> Items
    {
        get => _items;
        set => SetProperty(ref _items, value);
    }

    public BugReportDto? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value) && value is not null)
            {
                Notes = value.Notes;
                NewStatus = value.Status;
                UpdateStatusCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public BugReportStatus? SelectedStatus
    {
        get => _selectedStatus;
        set => SetProperty(ref _selectedStatus, value);
    }

    public int? ReportedByUserId
    {
        get => _reportedByUserId;
        set => SetProperty(ref _reportedByUserId, value);
    }

    public string? Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public BugReportStatus NewStatus
    {
        get => _newStatus;
        set => SetProperty(ref _newStatus, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchCommand.RaiseCanExecuteChanged();
                UpdateStatusCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public Array StatusValues => Enum.GetValues(typeof(BugReportStatus));

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand UpdateStatusCommand { get; }

    public BugReportsViewModel(
        BugReportService service,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _service = service;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy);
        UpdateStatusCommand = new AsyncRelayCommand(UpdateStatusAsync, () => !IsBusy && SelectedItem is not null);
    }

    public async Task SearchAsync()
    {
        try
        {
            IsBusy = true;

            var result = await _service.SearchAsync(SelectedStatus, ReportedByUserId);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Failed to load bug reports.");
                return;
            }

            Items = new ObservableCollection<BugReportDto>(result.Value);
        }
        catch (Exception ex)
        {
            await LogBugExceptionAsync(ex, "Bug report search failed", nameof(SearchAsync));
            _dialogService.ShowError("Failed to load bug reports. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task UpdateStatusAsync()
    {
        try
        {
            IsBusy = true;

            var result = await _service.UpdateStatusAsync(
                SelectedItem!.Id,
                NewStatus,
                Notes);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to update bug report.");
                return;
            }

            _dialogService.ShowInfo("Bug report updated successfully.");
            await SearchAsync();
        }
        catch (Exception ex)
        {
            await LogBugExceptionAsync(ex, "Bug report status update failed", nameof(UpdateStatusAsync));
            _dialogService.ShowError("Failed to update bug report. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task LogBugExceptionAsync(Exception exception, string title, string methodName)
    {
        return LogSafelyAsync(
            _exceptionLogger,
            exception,
            title,
            methodName,
            new ExceptionLogContext { MethodName = methodName }
                .Add("BugReportId", SelectedItem?.Id)
                .Add("Status", SelectedStatus)
                .Add("NewStatus", NewStatus)
                .Add("ReportedByUserId", ReportedByUserId));
    }
}
