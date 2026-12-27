using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminSettingsView : UserControl
{
    public SuperAdminSettingsView(SuperAdminSettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.LoadAsync();
            await viewModel.AnprSettings.LoadAsync(token);
            await viewModel.TrafficLightSettings.LoadAsync(token);
        });
    }
}
