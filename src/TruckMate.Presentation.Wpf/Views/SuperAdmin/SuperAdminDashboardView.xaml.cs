using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminDashboardView : UserControl
{
    public SuperAdminDashboardView(SuperAdminDashboardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.LoadAsync();
        });
    }
}
