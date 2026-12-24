using System.Windows.Controls;
using System.Windows.Input;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminSupplierView : UserControl
{
    public SuperAdminSupplierView(SuperAdminSupplierViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.LoadAsync(token);
        });
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is SuperAdminSupplierViewModel { IsModalOpen: true } viewModel)
        {
            viewModel.CloseModalCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SuperAdminSupplierViewModel { IsModalOpen: true } viewModel)
        {
            viewModel.CloseModalCommand.Execute(null);
        }
    }
}
