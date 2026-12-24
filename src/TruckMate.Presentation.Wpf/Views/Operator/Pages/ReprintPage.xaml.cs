using System;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Operator;

namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

public partial class ReprintPage : UserControl
{
    private readonly OperatorReprintViewModel _viewModel;

    public ReprintPage(OperatorReprintViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        Loaded += ReprintPage_Loaded;
    }

    private async void ReprintPage_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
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
//using TruckMate.Presentation.Wpf.ViewModels.Operator;

//namespace TruckMate.Presentation.Wpf.Views.Operator.Pages
////
//    /// <summary>
//    /// Interaction logic for ReprintPage.xaml
//    /// </summary>
//    public partial class ReprintPage : UserControl
//    {
//        public ReprintPage()
//        {
//            InitializeComponent();
//        }
//    }
//}
