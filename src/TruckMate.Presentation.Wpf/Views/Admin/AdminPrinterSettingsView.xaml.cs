using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminPrinterSettingsView : UserControl
{
    public AdminPrinterSettingsView(AdminPrinterSettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
