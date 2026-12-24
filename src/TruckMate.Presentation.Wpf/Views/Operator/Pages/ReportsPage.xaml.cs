using System;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Operator;

namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

public partial class ReportsPage : UserControl
{
    private readonly OperatorReportsViewModel _viewModel;

    public ReportsPage(OperatorReportsViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        ViewLifecycle.RunOnLoaded(this, token => _viewModel.InitializeAsync(token));

        // Do NOT dispose here if OperatorViewModel caches/reuses this page.
        // ViewLifecycle.DisposeDataContextOnUnloaded(this);
    }
}


//using System.Windows.Controls;
//using TruckMate.Presentation.Wpf.Common;
//using TruckMate.Presentation.Wpf.ViewModels.Operator;

//namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

//public partial class ReportsPage : UserControl
//{
//    public ReportsPage(OperatorReportsViewModel viewModel)
//    {
//        InitializeComponent();
//        DataContext = viewModel;
//        ViewLifecycle.DisposeDataContextOnUnloaded(this);
//    }
//}
