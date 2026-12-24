using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminAuditView : UserControl
{
    public SuperAdminAuditView(SuperAdminAuditViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.SearchAsync();
        });
    }
}
