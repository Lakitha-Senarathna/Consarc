using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminReportsView : UserControl
{
    public AdminReportsView(AdminReportsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}