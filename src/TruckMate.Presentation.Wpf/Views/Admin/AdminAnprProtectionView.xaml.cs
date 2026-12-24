using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminAnprProtectionView : UserControl
{
    public AdminAnprProtectionView(AdminAnprProtectionViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        ViewLifecycle.RunOnLoaded(this, token => viewModel.LoadAsync(token));
    }
}
