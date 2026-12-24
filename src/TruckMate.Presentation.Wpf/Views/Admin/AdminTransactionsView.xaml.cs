using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin
{
    /// <summary>
    /// Interaction logic for AdminTransactionsView.xaml
    /// </summary>
    public partial class AdminTransactionsView : UserControl
    {
        public AdminTransactionsView(AdminTransactionsViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewLifecycle.DisposeDataContextOnUnloaded(this);
        }
    }
}
