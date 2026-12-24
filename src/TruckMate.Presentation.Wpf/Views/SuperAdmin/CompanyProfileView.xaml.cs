using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class CompanyProfileView : UserControl
{
    public CompanyProfileView(CompanyProfileViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        // Always load the persisted profile when the page opens; Save is disabled until that load succeeds.
        TruckMate.Presentation.Wpf.Common.ViewLifecycle.RunOnLoaded(this, _ => viewModel.LoadAsync());
    }
}