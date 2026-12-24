using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminPdfTicketsView : UserControl
{
    public AdminPdfTicketsView(AdminPdfTicketsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}