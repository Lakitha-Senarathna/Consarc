using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Audit;

public sealed class AuditWindowViewModel : ViewModelBase
{
    private readonly CurrentSessionService _currentSessionService;

    public string WelcomeText =>
        _currentSessionService.CurrentUser is null
            ? "Welcome"
            : $"Welcome, {_currentSessionService.CurrentUser.Username} (Auditor)";

    public AuditWindowViewModel(CurrentSessionService currentSessionService)
    {
        _currentSessionService = currentSessionService;
    }
}