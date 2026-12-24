using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.System;
using TruckMate.Application.Features.System.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SystemErrorReportsViewModel : ViewModelBase
{
    private readonly SystemErrorReportService _service;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private ObservableCollection<SystemErrorReportDto> _items = new();
    private SystemErrorReportDto? _selectedItem;
    private ErrorSeverity? _selectedSeverity;
    private bool? _selectedResolved;
    private bool _isBusy;

    public ObservableCollection<SystemErrorReportDto> Items
    {
        get => _items;
        set => SetProperty(ref _items, value);
    }

    public SystemErrorReportDto? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
                ToggleResolvedCommand.RaiseCanExecuteChanged();
        }
    }

    public ErrorSeverity? SelectedSeverity
    {
        get => _selectedSeverity;
        set => SetProperty(ref _selectedSeverity, value);
    }

    public bool? SelectedResolved
    {
        get => _selectedResolved;
        set => SetProperty(ref _selectedResolved, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchCommand.RaiseCanExecuteChanged();
                ToggleResolvedCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public Array SeverityValues => Enum.GetValues(typeof(ErrorSeverity));

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand ToggleResolvedCommand { get; }

    public SystemErrorReportsViewModel(
        SystemErrorReportService service,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _service = service;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy);
        ToggleResolvedCommand = new AsyncRelayCommand(ToggleResolvedAsync, () => !IsBusy && SelectedItem is not null);
    }

    public async Task SearchAsync()
    {
        try
        {
            IsBusy = true;

            var result = await _service.SearchAsync(SelectedSeverity, SelectedResolved);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Failed to load system errors.");
                return;
            }

            Items = new ObservableCollection<SystemErrorReportDto>(result.Value);
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "System error report search failed",
                nameof(SearchAsync),
                new ExceptionLogContext { MethodName = nameof(SearchAsync) });
            _dialogService.ShowError("Failed to load system errors. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ToggleResolvedAsync()
    {
        try
        {
            IsBusy = true;

            var newStatus = !(SelectedItem?.IsResolved ?? false);

            var result = await _service.SetResolvedAsync(SelectedItem!.Id, newStatus);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to update error status.");
                return;
            }

            _dialogService.ShowInfo("Error status updated successfully.");
            await SearchAsync();
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "System error report status update failed",
                nameof(ToggleResolvedAsync),
                new ExceptionLogContext { MethodName = nameof(ToggleResolvedAsync) }.Add("ErrorReportId", SelectedItem?.Id));
            _dialogService.ShowError("Failed to update error status. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
