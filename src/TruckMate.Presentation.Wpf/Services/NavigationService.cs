using System.Windows.Controls;

namespace TruckMate.Presentation.Wpf.Services;

public sealed class NavigationService
{
    private UserControl? _currentView;

    public UserControl? CurrentView
    {
        get => _currentView;
        private set
        {
            _currentView = value;
            CurrentViewChanged?.Invoke();
        }
    }

    public event Action? CurrentViewChanged;

    public void Navigate(UserControl view)
    {
        CurrentView = view ?? throw new ArgumentNullException(nameof(view));
    }
}