using System.Windows.Controls;
using System.Windows.Input;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminSupplierView : UserControl
{
    public AdminSupplierView(AdminSupplierViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewLifecycle.RunOnLoaded(this, token => viewModel.InitializeAsync(token));
        ViewLifecycle.DisposeDataContextOnUnloaded(this);
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is AdminSupplierViewModel { IsModalOpen: true } viewModel)
        {
            viewModel.CloseModalCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is AdminSupplierViewModel { IsModalOpen: true } viewModel)
        {
            viewModel.CloseModalCommand.Execute(null);
        }
    }
}
