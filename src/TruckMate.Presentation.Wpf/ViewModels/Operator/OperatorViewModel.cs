using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Shared;
using TruckMate.Presentation.Wpf.Views;
using TruckMate.Presentation.Wpf.Views.Operator.Pages;
using TruckMate.Presentation.Wpf.Views.Shared;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

public sealed class OperatorViewModel : ViewModelBase
{
    private readonly CurrentSessionService _currentSessionService;
    private readonly IUserContext _userContext;
    private readonly Func<LoginWindow> _loginWindowFactory;

    // The Operation page is created with the window (it owns the weighing entry flow). Every other page is created
    // on navigation through a factory with its OWN short-lived scope (and DbContext) that is disposed when the page is
    // left, so pages never share one tracked context for the whole login and always load fresh data when opened.
    private readonly OperationPage _operationPage;
    private readonly Func<TransactionsPage> _transactionsPageFactory;
    private readonly Func<ReprintPage> _reprintPageFactory;
    private readonly Func<ReportsPage> _reportsPageFactory;
    private readonly Func<PdfTicketsPage> _pdfTicketsPageFactory;
    private readonly Func<ErpMasterDataSyncView> _erpMasterDataSyncPageFactory;
    private readonly Func<OperatorErpQueuePage> _erpQueuePageFactory;
    private readonly ErpQueueAttentionMonitor _attentionMonitor;

    private string _statusMessage = "Enter vehicle number and proceed.";
    private int _selectedMenuIndex = 2;
    private UserControl? _currentPage;

    public OperatorViewModel(
        CurrentSessionService currentSessionService,
        IUserContext userContext,
        OperationPage operationPage,
        Func<TransactionsPage> transactionsPageFactory,
        Func<ReprintPage> reprintPageFactory,
        Func<ReportsPage> reportsPageFactory,
        Func<PdfTicketsPage> pdfTicketsPageFactory,
        Func<ErpMasterDataSyncView> erpMasterDataSyncPageFactory,
        Func<OperatorErpQueuePage> erpQueuePageFactory,
        ErpQueueAttentionMonitor attentionMonitor,
        Func<LoginWindow> loginWindowFactory)
    {
        _currentSessionService = currentSessionService ?? throw new ArgumentNullException(nameof(currentSessionService));
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));

        _operationPage = operationPage ?? throw new ArgumentNullException(nameof(operationPage));
        _transactionsPageFactory = transactionsPageFactory ?? throw new ArgumentNullException(nameof(transactionsPageFactory));
        _reprintPageFactory = reprintPageFactory ?? throw new ArgumentNullException(nameof(reprintPageFactory));
        _reportsPageFactory = reportsPageFactory ?? throw new ArgumentNullException(nameof(reportsPageFactory));
        _pdfTicketsPageFactory = pdfTicketsPageFactory ?? throw new ArgumentNullException(nameof(pdfTicketsPageFactory));
        _erpMasterDataSyncPageFactory = erpMasterDataSyncPageFactory ?? throw new ArgumentNullException(nameof(erpMasterDataSyncPageFactory));
        _erpQueuePageFactory = erpQueuePageFactory ?? throw new ArgumentNullException(nameof(erpQueuePageFactory));

        _loginWindowFactory = loginWindowFactory ?? throw new ArgumentNullException(nameof(loginWindowFactory));
        _attentionMonitor = attentionMonitor ?? throw new ArgumentNullException(nameof(attentionMonitor));

        RotateLeftCommand = new RelayCommand(RotateLeft);
        RotateRightCommand = new RelayCommand(RotateRight);
        SelectMenuCommand = new RelayCommand<OperatorMenuItemViewModel>(SelectMenu);
        LogoutCommand = new RelayCommand(Logout);

        MenuItems.Add(new OperatorMenuItemViewModel
        {
            Title = "Reports",
            IconPath = "/Assets/Icons/operator-report.png"
        });

        MenuItems.Add(new OperatorMenuItemViewModel
        {
            Title = "Re-Print",
            IconPath = "/Assets/Icons/operator-reprint.png"
        });

        MenuItems.Add(new OperatorMenuItemViewModel
        {
            Title = "Operation",
            IconPath = "/Assets/Icons/operator-operation.png"
        });

        MenuItems.Add(new OperatorMenuItemViewModel
        {
            Title = "Transactions",
            IconPath = "/Assets/Icons/operator-transactions.png"
        });

        MenuItems.Add(new OperatorMenuItemViewModel
        {
            Title = "PDF",
            IconPath = "/Assets/Icons/operator-pdf.png"
        });

        MenuItems.Add(new OperatorMenuItemViewModel
        {
            Title = "ERP Data Sync",
            IconPath = "/Assets/Icons/operator-report.png"
        });

        MenuItems.Add(new OperatorMenuItemViewModel
        {
            Title = "ERP Pending Sync",
            IconPath = "/Assets/Icons/operator-transactions.png"
        });

        RefreshMenuLayout();
        CurrentPage = _operationPage;

        // Non-blocking "Odoo Sync" badge in the header; clicking it opens the ERP queue page.
        ErpAttention = new ErpAttentionBadgeViewModel(_attentionMonitor, OpenErpQueue);
    }

    public string Title => "TruckMate - Operator";

    public string CurrentUserText =>
        _currentSessionService.CurrentUser is null
            ? "Signed in as Operator"
            : $"Signed in as {_currentSessionService.CurrentUser.Username}";

    public ObservableCollection<OperatorMenuItemViewModel> MenuItems { get; } = new();

    public ErpAttentionBadgeViewModel ErpAttention { get; }

    public ICommand RotateLeftCommand { get; }
    public ICommand RotateRightCommand { get; }
    public ICommand SelectMenuCommand { get; }
    public RelayCommand LogoutCommand { get; }

    public UserControl? CurrentPage
    {
        get => _currentPage;
        set => SetProperty(ref _currentPage, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private void RotateLeft()
    {
        _selectedMenuIndex--;
        if (_selectedMenuIndex < 0)
            _selectedMenuIndex = MenuItems.Count - 1;

        RefreshMenuLayout();
    }

    private void RotateRight()
    {
        _selectedMenuIndex++;
        if (_selectedMenuIndex >= MenuItems.Count)
            _selectedMenuIndex = 0;

        RefreshMenuLayout();
    }

    private void SelectMenu(OperatorMenuItemViewModel? item)
    {
        if (item is null)
            return;

        var index = MenuItems.IndexOf(item);
        if (index < 0)
            return;

        _selectedMenuIndex = index;
        RefreshMenuLayout();
        SwitchPage(item.Title);
    }

    private void SwitchPage(string title)
    {
        CurrentPage = title switch
        {
            "Operation" => _operationPage,
            "Transactions" => _transactionsPageFactory(),
            "Re-Print" => _reprintPageFactory(),
            "Reports" => _reportsPageFactory(),
            "PDF" => _pdfTicketsPageFactory(),
            "ERP Data Sync" => _erpMasterDataSyncPageFactory(),
            "ERP Pending Sync" => _erpQueuePageFactory(),
            _ => _operationPage
        };

        if (CurrentPage?.DataContext is IAsyncInitializable initializable)
            _ = InitializeSelectedPageAsync(initializable);

        StatusMessage = $"Selected menu: {title}";

        // Returning to any page (notably Operation) refreshes the badge; it is a cheap counts-only read.
        _attentionMonitor.NotifyQueueChanged();
    }

    private void OpenErpQueue()
    {
        var item = MenuItems.FirstOrDefault(x => x.Title == "ERP Pending Sync");
        if (item is not null)
            SelectMenu(item);
    }

    private async Task InitializeSelectedPageAsync(IAsyncInitializable initializable)
    {
        try
        {
            await initializable.InitializeAsync(DisposalToken);
        }
        catch (OperationCanceledException) when (DisposalToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            StatusMessage = "The selected page could not be loaded. Please try again.";
        }
    }

    private void RefreshMenuLayout()
    {
        const double centerX = 380;
        const double centerY = 80;
        const double radiusX = 255;
        const double radiusY = 55;

        for (var i = 0; i < MenuItems.Count; i++)
        {
            var relative = NormalizeRelativeIndex(i - _selectedMenuIndex, MenuItems.Count);
            var item = MenuItems[i];

            var angle = relative * 0.58;
            var depth = Math.Cos(angle);
            var horizontal = Math.Sin(angle);

            var diameter = 72 + ((depth + 1.0) / 2.0) * 40;
            var iconSize = 24 + ((depth + 1.0) / 2.0) * 16;

            item.Left = centerX + (horizontal * radiusX) - (diameter / 2.0);
            item.Top = centerY - (depth * radiusY) - (diameter / 2.0);

            item.Diameter = diameter;
            item.IconSize = iconSize;
            item.Opacity = 0.42 + ((depth + 1.0) / 2.0) * 0.58;
            item.ZIndex = 10 + (int)Math.Round(depth * 10);
            item.IsSelected = relative == 0;
        }
    }

    private static int NormalizeRelativeIndex(int raw, int count)
    {
        if (raw > count / 2)
            raw -= count;

        if (raw < -count / 2)
            raw += count;

        return raw;
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        ErpAttention.Dispose();
        base.Dispose();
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
