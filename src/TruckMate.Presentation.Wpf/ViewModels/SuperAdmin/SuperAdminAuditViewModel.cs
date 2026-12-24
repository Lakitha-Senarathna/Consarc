using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Audit;
using TruckMate.Application.Features.Audit.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminAuditViewModel : ViewModelBase
{
    private readonly AuditLogService _auditLogService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private ObservableCollection<AuditTrailDto> _items = new();
    private AuditTrailDto? _selectedItem;

    private DateTime? _fromDate = DateTime.Today.AddDays(-7);
    private DateTime? _toDate = DateTime.Today;
    private int? _userId;
    private string? _actionType;
    private bool _isBusy;

    public ObservableCollection<AuditTrailDto> Items
    {
        get => _items;
        set => SetProperty(ref _items, value);
    }

    public AuditTrailDto? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
    }

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value);
    }

    public int? UserId
    {
        get => _userId;
        set => SetProperty(ref _userId, value);
    }

    public string? ActionType
    {
        get => _actionType;
        set => SetProperty(ref _actionType, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
                SearchCommand.RaiseCanExecuteChanged();
        }
    }

    public AsyncRelayCommand SearchCommand { get; }

    public SuperAdminAuditViewModel(
        AuditLogService auditLogService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _auditLogService = auditLogService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy);
    }

    public async Task SearchAsync()
    {
        try
        {
            IsBusy = true;

            var result = await _auditLogService.SearchAsync(
                FromDate,
                ToDate?.Date.AddDays(1).AddTicks(-1),
                UserId,
                ActionType);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Failed to load audit logs.");
                return;
            }

            Items = new ObservableCollection<AuditTrailDto>(result.Value);
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Super Admin audit search failed",
                nameof(SearchAsync),
                new ExceptionLogContext { MethodName = nameof(SearchAsync) }
                    .Add("FromDate", FromDate)
                    .Add("ToDate", ToDate)
                    .Add("UserId", UserId)
                    .Add("ActionType", ActionType));
            _dialogService.ShowError("Failed to load audit logs. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
