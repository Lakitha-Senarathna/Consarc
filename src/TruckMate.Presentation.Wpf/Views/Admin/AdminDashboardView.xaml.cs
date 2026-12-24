using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminDashboardView : UserControl
{
    public AdminDashboardView(AdminDashboardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewLifecycle.RunOnLoaded(this, token => viewModel.InitializeAsync(token));
        ViewLifecycle.DisposeDataContextOnUnloaded(this);
    }
}
