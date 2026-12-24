using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Operator;

namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

public partial class OperatorErpQueuePage : UserControl
{
    public OperatorErpQueuePage(OperatorErpQueueViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
