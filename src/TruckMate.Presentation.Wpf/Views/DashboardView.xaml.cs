using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels;

namespace TruckMate.Presentation.Wpf.Views;

public partial class DashboardView : UserControl
{
    public DashboardView(DashboardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}