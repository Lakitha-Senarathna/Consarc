using System;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Operator;

namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

public partial class TransactionsPage : UserControl
{
    private readonly OperatorTransactionsViewModel _viewModel;

    public TransactionsPage(OperatorTransactionsViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        // Do NOT dispose on Unloaded.
        // This page is cached/reused by OperatorViewModel.
        // ViewLifecycle.DisposeDataContextOnUnloaded(this);
    }
}



//using System;
//using System.Collections.Generic;
//using System.Linq;
//using System.Text;
//using System.Threading.Tasks;
//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Data;
//using System.Windows.Documents;
//using System.Windows.Input;
//using System.Windows.Media;
//using System.Windows.Media.Imaging;
//using System.Windows.Navigation;
//using System.Windows.Shapes;
//using TruckMate.Presentation.Wpf.Common;
//using TruckMate.Presentation.Wpf.ViewModels.Operator;

//namespace TruckMate.Presentation.Wpf.Views.Operator.Pages
//{
//    /// <summary>
//    /// Interaction logic for TransactionsPage.xaml
//    /// </summary>
//    public partial class TransactionsPage : UserControl
//    {
//        public TransactionsPage(OperatorTransactionsViewModel viewModel)
//        {
//            InitializeComponent();
//            DataContext = viewModel;
//            ViewLifecycle.DisposeDataContextOnUnloaded(this);
//        }
//    }
//}
