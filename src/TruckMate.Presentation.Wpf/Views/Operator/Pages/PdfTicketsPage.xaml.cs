using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Operator;

namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

public partial class PdfTicketsPage : UserControl
{
    private readonly OperatorPdfTicketsViewModel _viewModel;

    public PdfTicketsPage(OperatorPdfTicketsViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        ViewLifecycle.RunOnLoaded(this, InitializeAsync);

        // Do NOT dispose on Unloaded.
        // This page is cached/reused by OperatorViewModel.
        // ViewLifecycle.DisposeDataContextOnUnloaded(this);
    }

    private Task InitializeAsync(CancellationToken cancellationToken)
    {
        return _viewModel.InitializeAsync();
    }
}



//using System.Windows.Controls;
//using TruckMate.Presentation.Wpf.Common;
//using TruckMate.Presentation.Wpf.ViewModels.Operator;

//namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

//public partial class PdfTicketsPage : UserControl
//{
//    public PdfTicketsPage(OperatorPdfTicketsViewModel viewModel)
//    {
//        InitializeComponent();
//        DataContext = viewModel;
//        ViewLifecycle.RunOnLoaded(this, token => viewModel.InitializeAsync());
//        ViewLifecycle.DisposeDataContextOnUnloaded(this);
//    }
//}