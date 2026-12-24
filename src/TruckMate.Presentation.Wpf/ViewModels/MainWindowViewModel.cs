using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.Views;
using TruckMate.Presentation.Wpf.Views.Transactions;

namespace TruckMate.Presentation.Wpf.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly NavigationService _navigationService;
    private readonly Func<DashboardView> _dashboardViewFactory;
    private readonly Func<FirstWeightView> _firstWeightViewFactory;
    private readonly Func<SecondWeightView> _secondWeightViewFactory;
    private UserControl? _currentView;

    public string Title => "TruckMate";

    public UserControl? CurrentView
    {
        get => _currentView;
        private set => SetProperty(ref _currentView, value);
    }

    public RelayCommand ShowDashboardCommand { get; }
    public RelayCommand ShowFirstWeightCommand { get; }
    public RelayCommand ShowSecondWeightCommand { get; }

    public MainWindowViewModel(
        NavigationService navigationService,
        Func<DashboardView> dashboardViewFactory,
        Func<FirstWeightView> firstWeightViewFactory,
        Func<SecondWeightView> secondWeightViewFactory)
    {
        _navigationService = navigationService;
        _dashboardViewFactory = dashboardViewFactory;
        _firstWeightViewFactory = firstWeightViewFactory;
        _secondWeightViewFactory = secondWeightViewFactory;

        ShowDashboardCommand = new RelayCommand(ShowDashboard);
        ShowFirstWeightCommand = new RelayCommand(ShowFirstWeight);
        ShowSecondWeightCommand = new RelayCommand(ShowSecondWeight);

        _navigationService.CurrentViewChanged += OnCurrentViewChanged;

        ShowDashboard();
    }

    private void OnCurrentViewChanged()
    {
        CurrentView = _navigationService.CurrentView;
    }

    private void ShowDashboard()
    {
        _navigationService.Navigate(_dashboardViewFactory());
    }

    private void ShowFirstWeight()
    {
        _navigationService.Navigate(_firstWeightViewFactory());
    }

    private void ShowSecondWeight()
    {
        _navigationService.Navigate(_secondWeightViewFactory());
    }
}
