using System.Windows;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminLicenseView : UserControl
{
    public SuperAdminLicenseView(SuperAdminLicenseViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.LoadAsync();
        });
    }

    private void CopyMachineUuid_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SuperAdminLicenseViewModel vm && !string.IsNullOrEmpty(vm.MachineUuid))
        {
            Clipboard.SetText(vm.MachineUuid);
        }
    }
}
