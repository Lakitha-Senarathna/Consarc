using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Shared;
using TruckMate.Presentation.Wpf.Views;
using TruckMate.Presentation.Wpf.Views.Admin;
using TruckMate.Presentation.Wpf.Views.Shared;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminWindowViewModel : ViewModelBase
{
    private readonly CurrentSessionService _currentSessionService;
    private readonly IUserContext _userContext;
    private readonly IExceptionLogger _exceptionLogger;

    private readonly Func<AdminDashboardView> _dashboardFactory;
    private readonly Func<AdminOperatorsView> _operatorsFactory;
    private readonly Func<AdminSupplierView> _suppliersFactory;
    private readonly Func<AdminMaterialView> _materialsFactory;
    private readonly Func<AdminBagManagementView> _bagsFactory;
    private readonly Func<ErpMasterDataSyncView> _erpDataSyncFactory;
    private readonly Func<ErpSyncMonitorView> _erpSyncMonitorFactory;
    private readonly Func<AdminTransporterView> _transportersFactory;
    private readonly Func<AdminVehicleView> _vehiclesFactory;
    private readonly Func<AdminTransactionsView> _transactionsFactory;
    private readonly Func<AdminReportsView> _reportsFactory;
    private readonly Func<AdminPdfTicketsView> _pdfTicketsFactory;
    private readonly Func<AdminPrinterSettingsView> _printerSettingsFactory;
    private readonly Func<AdminAnprProtectionView> _anprProtectionFactory;
    private readonly Func<LoginWindow> _loginWindowFactory;
    private readonly ErpQueueAttentionMonitor _attentionMonitor;

    private UserControl? _currentView;
    private string _selectedNavKey = string.Empty;
    private CancellationTokenSource? _navigationCts;

    public string Title => "TruckMate - Admin";

    public string CurrentUserText =>
        _currentSessionService.CurrentUser is null
            ? "Signed in as Admin"
            : $"Signed in as {_currentSessionService.CurrentUser.Username}";

    public UserControl? CurrentView
    {
        get => _currentView;
        set => SetProperty(ref _currentView, value);
    }

    public ErpAttentionBadgeViewModel ErpAttention { get; }

    public RelayCommand ShowDashboardCommand { get; }
    public RelayCommand ShowOperatorsCommand { get; }
    public RelayCommand ShowSuppliersCommand { get; }
    public RelayCommand ShowMaterialsCommand { get; }
    public RelayCommand ShowBagsCommand { get; }
    public RelayCommand ShowErpDataSyncCommand { get; }
    public RelayCommand ShowErpSyncMonitorCommand { get; }
    public RelayCommand ShowTransportersCommand { get; }
    public RelayCommand ShowVehiclesCommand { get; }
    public RelayCommand ShowTransactionsCommand { get; }
    public RelayCommand ShowReportsCommand { get; }
    public RelayCommand ShowPdfTicketsCommand { get; }
    public RelayCommand ShowPrinterSettingsCommand { get; }
    public RelayCommand ShowAnprProtectionCommand { get; }
    public RelayCommand LogoutCommand { get; }

    public string DashboardNavTag => _selectedNavKey == "Dashboard" ? "Active" : string.Empty;
    public string OperatorsNavTag => _selectedNavKey == "Operators" ? "Active" : string.Empty;
    public string SuppliersNavTag => _selectedNavKey == "Suppliers" ? "Active" : string.Empty;
    public string MaterialsNavTag => _selectedNavKey == "Materials" ? "Active" : string.Empty;
    public string BagsNavTag => _selectedNavKey == "Bags" ? "Active" : string.Empty;
    public string ErpDataSyncNavTag => _selectedNavKey == "ErpDataSync" ? "Active" : string.Empty;
    public string ErpSyncMonitorNavTag => _selectedNavKey == "ErpSyncMonitor" ? "Active" : string.Empty;
    public string TransportersNavTag => _selectedNavKey == "Transporters" ? "Active" : string.Empty;
    public string VehiclesNavTag => _selectedNavKey == "Vehicles" ? "Active" : string.Empty;
    public string TransactionsNavTag => _selectedNavKey == "Transactions" ? "Active" : string.Empty;
    public string ReportsNavTag => _selectedNavKey == "Reports" ? "Active" : string.Empty;
    public string PdfTicketsNavTag => _selectedNavKey == "PdfTickets" ? "Active" : string.Empty;
    public string PrinterSettingsNavTag => _selectedNavKey == "PrinterSettings" ? "Active" : string.Empty;
    public string AnprProtectionNavTag => _selectedNavKey == "AnprProtection" ? "Active" : string.Empty;

    public AdminWindowViewModel(
        CurrentSessionService currentSessionService,
        IUserContext userContext,
        IExceptionLogger exceptionLogger,
        Func<AdminDashboardView> dashboardFactory,
        Func<AdminOperatorsView> operatorsFactory,
        Func<AdminSupplierView> suppliersFactory,
        Func<AdminMaterialView> materialsFactory,
        Func<AdminBagManagementView> bagsFactory,
        Func<ErpMasterDataSyncView> erpDataSyncFactory,
        Func<ErpSyncMonitorView> erpSyncMonitorFactory,
        Func<AdminTransporterView> transportersFactory,
        Func<AdminVehicleView> vehiclesFactory,
        Func<AdminTransactionsView> transactionsFactory,
        Func<AdminReportsView> reportsFactory,
        Func<AdminPdfTicketsView> pdfTicketsFactory,
        Func<AdminPrinterSettingsView> printerSettingsFactory,
        Func<AdminAnprProtectionView> anprProtectionFactory,
        ErpQueueAttentionMonitor attentionMonitor,
        Func<LoginWindow> loginWindowFactory)
    {
        _currentSessionService = currentSessionService ?? throw new ArgumentNullException(nameof(currentSessionService));
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        _dashboardFactory = dashboardFactory ?? throw new ArgumentNullException(nameof(dashboardFactory));
        _operatorsFactory = operatorsFactory ?? throw new ArgumentNullException(nameof(operatorsFactory));
        _suppliersFactory = suppliersFactory ?? throw new ArgumentNullException(nameof(suppliersFactory));
        _materialsFactory = materialsFactory ?? throw new ArgumentNullException(nameof(materialsFactory));
        _bagsFactory = bagsFactory ?? throw new ArgumentNullException(nameof(bagsFactory));
        _erpDataSyncFactory = erpDataSyncFactory ?? throw new ArgumentNullException(nameof(erpDataSyncFactory));
        _erpSyncMonitorFactory = erpSyncMonitorFactory ?? throw new ArgumentNullException(nameof(erpSyncMonitorFactory));
        _transportersFactory = transportersFactory ?? throw new ArgumentNullException(nameof(transportersFactory));
        _vehiclesFactory = vehiclesFactory ?? throw new ArgumentNullException(nameof(vehiclesFactory));
        _transactionsFactory = transactionsFactory ?? throw new ArgumentNullException(nameof(transactionsFactory));
        _reportsFactory = reportsFactory ?? throw new ArgumentNullException(nameof(reportsFactory));
        _pdfTicketsFactory = pdfTicketsFactory ?? throw new ArgumentNullException(nameof(pdfTicketsFactory));
        _printerSettingsFactory = printerSettingsFactory ?? throw new ArgumentNullException(nameof(printerSettingsFactory));
        _anprProtectionFactory = anprProtectionFactory ?? throw new ArgumentNullException(nameof(anprProtectionFactory));
        _loginWindowFactory = loginWindowFactory ?? throw new ArgumentNullException(nameof(loginWindowFactory));
        _attentionMonitor = attentionMonitor ?? throw new ArgumentNullException(nameof(attentionMonitor));

        ShowDashboardCommand = new RelayCommand(ShowDashboard);
        ShowOperatorsCommand = new RelayCommand(ShowOperators);
        ShowSuppliersCommand = new RelayCommand(ShowSuppliers);
        ShowMaterialsCommand = new RelayCommand(ShowMaterials);
        ShowBagsCommand = new RelayCommand(ShowBags);
        ShowErpDataSyncCommand = new RelayCommand(ShowErpDataSync);
        ShowErpSyncMonitorCommand = new RelayCommand(ShowErpSyncMonitor);
        ShowTransportersCommand = new RelayCommand(ShowTransporters);
        ShowVehiclesCommand = new RelayCommand(ShowVehicles);
        ShowTransactionsCommand = new RelayCommand(ShowTransactions);
        ShowReportsCommand = new RelayCommand(ShowReports);
        ShowPdfTicketsCommand = new RelayCommand(ShowPdfTickets);
        ShowPrinterSettingsCommand = new RelayCommand(ShowPrinterSettings);
        ShowAnprProtectionCommand = new RelayCommand(ShowAnprProtection);
        LogoutCommand = new RelayCommand(Logout);

        // Non-blocking "Odoo Sync" badge; clicking it opens the detailed ERP Sync Monitor.
        ErpAttention = new ErpAttentionBadgeViewModel(_attentionMonitor, ShowErpSyncMonitor);

        ShowDashboard();
    }

    private async Task SetCurrentViewAsync(UserControl view, string key)
    {
        _navigationCts?.Cancel();
        _navigationCts?.Dispose();
        _navigationCts = CancellationTokenSource.CreateLinkedTokenSource(DisposalToken);
        var token = _navigationCts.Token;

        SetSelectedNav(key);
        CurrentView = view;

        if (view.DataContext is IAsyncInitializable initializable)
        {
            try
            {
                await initializable.InitializeAsync(token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                await LogSafelyAsync(
                    _exceptionLogger,
                    ex,
                    "Admin view initialization failed",
                    nameof(SetCurrentViewAsync),
                    new ExceptionLogContext { MethodName = nameof(SetCurrentViewAsync) }.Add("NavigationKey", key));
                if (!IsDisposed)
                {
                    MessageBox.Show(
                        "Failed to load this Admin view. The error was logged.",
                        "Load Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }
    }

    private void ShowDashboard()
    {
        _ = SetCurrentViewAsync(_dashboardFactory(), "Dashboard");
    }

    private void ShowOperators()
    {
        _ = SetCurrentViewAsync(_operatorsFactory(), "Operators");
    }

    private void ShowSuppliers()
    {
        _ = SetCurrentViewAsync(_suppliersFactory(), "Suppliers");
    }

    private void ShowMaterials()
    {
        _ = SetCurrentViewAsync(_materialsFactory(), "Materials");
    }

    private void ShowBags()
    {
        _ = SetCurrentViewAsync(_bagsFactory(), "Bags");
    }

    private void ShowErpDataSync()
    {
        _ = SetCurrentViewAsync(_erpDataSyncFactory(), "ErpDataSync");
    }

    private void ShowErpSyncMonitor()
    {
        _ = SetCurrentViewAsync(_erpSyncMonitorFactory(), "ErpSyncMonitor");
    }

    private void ShowTransporters()
    {
        _ = SetCurrentViewAsync(_transportersFactory(), "Transporters");
    }

    private void ShowVehicles()
    {
        _ = SetCurrentViewAsync(_vehiclesFactory(), "Vehicles");
    }

    private void ShowTransactions()
    {
        _ = SetCurrentViewAsync(_transactionsFactory(), "Transactions");
    }

    private void ShowReports()
    {
        _ = SetCurrentViewAsync(_reportsFactory(), "Reports");
    }

    private void ShowPdfTickets()
    {
        _ = SetCurrentViewAsync(_pdfTicketsFactory(), "PdfTickets");
    }

    private void ShowPrinterSettings()
    {
        _ = SetCurrentViewAsync(_printerSettingsFactory(), "PrinterSettings");
    }

    private void ShowAnprProtection()
    {
        _ = SetCurrentViewAsync(_anprProtectionFactory(), "AnprProtection");
    }

    private void Logout()
    {
        var result = MessageBox.Show(
            "Are you sure you want to logout?",
            "Confirm Logout",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
            return;

        _userContext.Clear();

        var loginWindow = _loginWindowFactory();
        System.Windows.Application.Current.MainWindow = loginWindow;
        loginWindow.Show();

        var currentWindow = System.Windows.Application.Current.Windows
            .OfType<Window>()
            .FirstOrDefault(w => ReferenceEquals(w.DataContext, this));

        currentWindow?.Close();
    }

    private void SetSelectedNav(string key)
    {
        _selectedNavKey = key;

        OnPropertyChanged(nameof(DashboardNavTag));
        OnPropertyChanged(nameof(OperatorsNavTag));
        OnPropertyChanged(nameof(SuppliersNavTag));
        OnPropertyChanged(nameof(MaterialsNavTag));
        OnPropertyChanged(nameof(BagsNavTag));
        OnPropertyChanged(nameof(ErpDataSyncNavTag));
        OnPropertyChanged(nameof(ErpSyncMonitorNavTag));
        OnPropertyChanged(nameof(TransportersNavTag));
        OnPropertyChanged(nameof(VehiclesNavTag));
        OnPropertyChanged(nameof(TransactionsNavTag));
        OnPropertyChanged(nameof(ReportsNavTag));
        OnPropertyChanged(nameof(PdfTicketsNavTag));
        OnPropertyChanged(nameof(PrinterSettingsNavTag));
        OnPropertyChanged(nameof(AnprProtectionNavTag));
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        ErpAttention.Dispose();
        _navigationCts?.Cancel();
        _navigationCts?.Dispose();
        if (CurrentView?.DataContext is IDisposable disposable)
            disposable.Dispose();

        base.Dispose();
    }
}
