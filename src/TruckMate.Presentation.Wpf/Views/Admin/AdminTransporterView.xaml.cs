using System.Windows.Controls;
using System.Windows.Input;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminTransporterView : UserControl
{
    public AdminTransporterView(AdminTransporterViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.InitializeAsync(token);
        });
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is AdminTransporterViewModel vm && vm.IsModalOpen)
        {
            vm.CloseModalCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is AdminTransporterViewModel vm && vm.IsModalOpen)
        {
            vm.CloseModalCommand.Execute(null);
        }
    }
}
