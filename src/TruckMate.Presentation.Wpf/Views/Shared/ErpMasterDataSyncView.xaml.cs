using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Shared;

namespace TruckMate.Presentation.Wpf.Views.Shared;

public partial class ErpMasterDataSyncView : UserControl
{
    public ErpMasterDataSyncView(ErpMasterDataSyncViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
