using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Transactions;

namespace TruckMate.Presentation.Wpf.Views.Transactions;

public partial class SecondWeightView : UserControl
{
    public SecondWeightView(SecondWeightViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}