using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels;

public sealed class DashboardViewModel : ViewModelBase
{
    private readonly CurrentSessionService _currentSessionService;

    public string WelcomeText =>
        _currentSessionService.CurrentUser is null
            ? "Welcome to TruckMate"
            : $"Welcome, {_currentSessionService.CurrentUser.Username}";

    public DashboardViewModel(CurrentSessionService currentSessionService)
    {
        _currentSessionService = currentSessionService;
    }
}