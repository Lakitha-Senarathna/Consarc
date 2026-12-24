using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Views;
using TruckMate.Presentation.Wpf.Views.Shared;
using TruckMate.Presentation.Wpf.Views.SuperAdmin;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminWindowViewModel : ViewModelBase
{
    private readonly IUserContext _userContext;

    private readonly Func<SuperAdminDashboardView> _dashboardFactory;
    private readonly Func<UserManagementView> _usersFactory;
    private readonly Func<SuperAdminSupplierView> _suppliersFactory;
    private readonly Func<SuperAdminMaterialView> _materialsFactory;
    private readonly Func<SuperAdminBagManagementView> _bagsFactory;
    private readonly Func<SuperAdminGatePassErpView> _erpIntegrationFactory;
    private readonly Func<ErpMasterDataSyncView> _erpDataSyncFactory;
    private readonly Func<ErpSyncMonitorView> _erpSyncMonitorFactory;
    private readonly Func<SuperAdminSettingsView> _settingsFactory;
    private readonly Func<SuperAdminAuditView> _auditFactory;
    private readonly Func<SuperAdminLicenseView> _licenseFactory;
    private readonly Func<SystemErrorReportsView> _systemErrorsFactory;
    private readonly Func<BugReportsView> _bugReportsFactory;
    private readonly Func<LoginWindow> _loginWindowFactory;
    private readonly Func<CompanyProfileView> _companyProfileFactory;

    private UserControl? _currentView;
    private string _selectedNavKey = "Dashboard";

    public string Title => "TruckMate - Super Admin";
    public string CurrentUserText => "Signed in as Super Admin";

    public UserControl? CurrentView
    {
        get => _currentView;
        set => SetProperty(ref _currentView, value);
    }

    public RelayCommand ShowDashboardCommand { get; }
    public RelayCommand ShowUsersCommand { get; }
    public RelayCommand ShowSuppliersCommand { get; }
    public RelayCommand ShowMaterialsCommand { get; }
    public RelayCommand ShowBagsCommand { get; }
    public RelayCommand ShowErpIntegrationCommand { get; }
    public RelayCommand ShowErpDataSyncCommand { get; }
    public RelayCommand ShowErpSyncMonitorCommand { get; }
    public RelayCommand ShowSettingsCommand { get; }
    public RelayCommand ShowAuditCommand { get; }
    public RelayCommand ShowLicenseCommand { get; }
    public RelayCommand ShowSystemErrorsCommand { get; }
    public RelayCommand ShowBugReportsCommand { get; }
    public RelayCommand LogoutCommand { get; }

    public RelayCommand ShowCompanyProfileCommand { get; }

    public string DashboardNavTag => _selectedNavKey == "Dashboard" ? "Active" : string.Empty;
    public string UsersNavTag => _selectedNavKey == "Users" ? "Active" : string.Empty;
    public string SuppliersNavTag => _selectedNavKey == "Suppliers" ? "Active" : string.Empty;
    public string MaterialsNavTag => _selectedNavKey == "Materials" ? "Active" : string.Empty;
    public string BagsNavTag => _selectedNavKey == "Bags" ? "Active" : string.Empty;
    public string ErpIntegrationNavTag => _selectedNavKey == "ErpIntegration" ? "Active" : string.Empty;
    public string ErpDataSyncNavTag => _selectedNavKey == "ErpDataSync" ? "Active" : string.Empty;
    public string ErpSyncMonitorNavTag => _selectedNavKey == "ErpSyncMonitor" ? "Active" : string.Empty;
    public string SettingsNavTag => _selectedNavKey == "Settings" ? "Active" : string.Empty;
    public string AuditNavTag => _selectedNavKey == "Audit" ? "Active" : string.Empty;
    public string LicenseNavTag => _selectedNavKey == "License" ? "Active" : string.Empty;
    public string SystemErrorsNavTag => _selectedNavKey == "SystemErrors" ? "Active" : string.Empty;
    public string BugReportsNavTag => _selectedNavKey == "BugReports" ? "Active" : string.Empty;
    public string CompanyProfileNavTag => _selectedNavKey == "CompanyProfile" ? "Active" : string.Empty;

    public SuperAdminWindowViewModel(
        IUserContext userContext,
        Func<SuperAdminDashboardView> dashboardFactory,
        Func<UserManagementView> usersFactory,
        Func<SuperAdminSupplierView> suppliersFactory,
        Func<SuperAdminMaterialView> materialsFactory,
        Func<SuperAdminBagManagementView> bagsFactory,
        Func<SuperAdminGatePassErpView> erpIntegrationFactory,
        Func<ErpMasterDataSyncView> erpDataSyncFactory,
        Func<ErpSyncMonitorView> erpSyncMonitorFactory,
        Func<SuperAdminSettingsView> settingsFactory,
        Func<SuperAdminAuditView> auditFactory,
        Func<SuperAdminLicenseView> licenseFactory,
        Func<SystemErrorReportsView> systemErrorsFactory,
        Func<BugReportsView> bugReportsFactory,
        Func<CompanyProfileView> companyProfileFactory,
        Func<LoginWindow> loginWindowFactory)
    {
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));

        _dashboardFactory = dashboardFactory ?? throw new ArgumentNullException(nameof(dashboardFactory));
        _usersFactory = usersFactory ?? throw new ArgumentNullException(nameof(usersFactory));
        _suppliersFactory = suppliersFactory ?? throw new ArgumentNullException(nameof(suppliersFactory));
        _materialsFactory = materialsFactory ?? throw new ArgumentNullException(nameof(materialsFactory));
        _bagsFactory = bagsFactory ?? throw new ArgumentNullException(nameof(bagsFactory));
        _erpIntegrationFactory = erpIntegrationFactory ?? throw new ArgumentNullException(nameof(erpIntegrationFactory));
        _erpDataSyncFactory = erpDataSyncFactory ?? throw new ArgumentNullException(nameof(erpDataSyncFactory));
        _erpSyncMonitorFactory = erpSyncMonitorFactory ?? throw new ArgumentNullException(nameof(erpSyncMonitorFactory));
        _settingsFactory = settingsFactory ?? throw new ArgumentNullException(nameof(settingsFactory));
        _auditFactory = auditFactory ?? throw new ArgumentNullException(nameof(auditFactory));
        _licenseFactory = licenseFactory ?? throw new ArgumentNullException(nameof(licenseFactory));
        _systemErrorsFactory = systemErrorsFactory ?? throw new ArgumentNullException(nameof(systemErrorsFactory));
        _bugReportsFactory = bugReportsFactory ?? throw new ArgumentNullException(nameof(bugReportsFactory));
        _loginWindowFactory = loginWindowFactory ?? throw new ArgumentNullException(nameof(loginWindowFactory));
        _companyProfileFactory = companyProfileFactory ?? throw new ArgumentNullException(nameof(companyProfileFactory));

        ShowDashboardCommand = new RelayCommand(ShowDashboard);
        ShowUsersCommand = new RelayCommand(ShowUsers);
        ShowSuppliersCommand = new RelayCommand(ShowSuppliers);
        ShowMaterialsCommand = new RelayCommand(ShowMaterials);
        ShowBagsCommand = new RelayCommand(ShowBags);
        ShowErpIntegrationCommand = new RelayCommand(ShowErpIntegration);
        ShowErpDataSyncCommand = new RelayCommand(ShowErpDataSync);
        ShowErpSyncMonitorCommand = new RelayCommand(ShowErpSyncMonitor);
        ShowSettingsCommand = new RelayCommand(ShowSettings);
        ShowAuditCommand = new RelayCommand(ShowAudit);
        ShowLicenseCommand = new RelayCommand(ShowLicense);
        ShowSystemErrorsCommand = new RelayCommand(ShowSystemErrors);
        ShowBugReportsCommand = new RelayCommand(ShowBugReports);
        LogoutCommand = new RelayCommand(Logout);
        ShowCompanyProfileCommand = new RelayCommand(ShowCompanyProfile);

        ShowDashboard();
    }

    private void ShowDashboard()
    {
        SetSelectedNav("Dashboard");
        CurrentView = _dashboardFactory();
    }

    private void ShowUsers()
    {
        SetSelectedNav("Users");
        CurrentView = _usersFactory();
    }

    private void ShowSuppliers()
    {
        SetSelectedNav("Suppliers");
        CurrentView = _suppliersFactory();
    }

    private void ShowMaterials()
    {
        SetSelectedNav("Materials");
        CurrentView = _materialsFactory();
    }

    private void ShowBags()
    {
        SetSelectedNav("Bags");
        CurrentView = _bagsFactory();
    }

    private void ShowErpIntegration()
    {
        SetSelectedNav("ErpIntegration");
        CurrentView = _erpIntegrationFactory();
    }

    private void ShowErpDataSync()
    {
        SetSelectedNav("ErpDataSync");
        CurrentView = _erpDataSyncFactory();
    }

    private void ShowErpSyncMonitor()
    {
        SetSelectedNav("ErpSyncMonitor");
        CurrentView = _erpSyncMonitorFactory();
    }

    private void ShowSettings()
    {
        SetSelectedNav("Settings");
        CurrentView = _settingsFactory();
    }

    private void ShowAudit()
    {
        SetSelectedNav("Audit");
        CurrentView = _auditFactory();
    }

    private void ShowLicense()
    {
        SetSelectedNav("License");
        CurrentView = _licenseFactory();
    }

    private void ShowSystemErrors()
    {
        SetSelectedNav("SystemErrors");
        CurrentView = _systemErrorsFactory();
    }

    private void ShowBugReports()
    {
        SetSelectedNav("BugReports");
        CurrentView = _bugReportsFactory();
    }

    private void ShowCompanyProfile()
    {
        SetSelectedNav("CompanyProfile");
        CurrentView = _companyProfileFactory();
    }

    private void SetSelectedNav(string key)
    {
        _selectedNavKey = key;

        OnPropertyChanged(nameof(DashboardNavTag));
        OnPropertyChanged(nameof(UsersNavTag));
        OnPropertyChanged(nameof(SuppliersNavTag));
        OnPropertyChanged(nameof(MaterialsNavTag));
        OnPropertyChanged(nameof(BagsNavTag));
        OnPropertyChanged(nameof(ErpIntegrationNavTag));
        OnPropertyChanged(nameof(ErpDataSyncNavTag));
        OnPropertyChanged(nameof(ErpSyncMonitorNavTag));
        OnPropertyChanged(nameof(SettingsNavTag));
        OnPropertyChanged(nameof(AuditNavTag));
        OnPropertyChanged(nameof(LicenseNavTag));
        OnPropertyChanged(nameof(SystemErrorsNavTag));
        OnPropertyChanged(nameof(BugReportsNavTag));
        OnPropertyChanged(nameof(CompanyProfileNavTag));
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
}
