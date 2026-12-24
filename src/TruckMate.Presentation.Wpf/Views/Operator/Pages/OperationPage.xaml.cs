using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Operator;

namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

public partial class OperationPage : UserControl
{
    private readonly OperationPageViewModel _viewModel;

    public OperationPage(OperationPageViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        Loaded += OperationPage_Loaded;
        IsVisibleChanged += OperationPage_IsVisibleChanged;

        ViewLifecycle.RunOnLoaded(this, token => _viewModel.InitializeAsync(token));

        // IMPORTANT:
        // Do NOT dispose DataContext on Unloaded.
        // OperatorViewModel caches/reuses this page instance.
        // ViewLifecycle.DisposeDataContextOnUnloaded(this);
    }

    private void OperationPage_Loaded(object sender, RoutedEventArgs e)
    {
        FocusVehicleNumber();
    }

    private void OperationPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
            FocusVehicleNumber();
    }

    private void VehicleNumberTextBox_Loaded(object sender, RoutedEventArgs e)
    {
        FocusVehicleNumber();
    }

    private void FocusVehicleNumber()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!VehicleNumberTextBox.IsVisible || !VehicleNumberTextBox.IsEnabled)
                return;

            Keyboard.ClearFocus();

            VehicleNumberTextBox.Focus();
            Keyboard.Focus(VehicleNumberTextBox);

            VehicleNumberTextBox.CaretIndex = VehicleNumberTextBox.Text?.Length ?? 0;
            VehicleNumberTextBox.SelectionLength = 0;
        }), DispatcherPriority.ApplicationIdle);
    }

    private async void PendingTransactionsDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PendingTransactionsDataGrid.SelectedItem is not TruckMate.Application.DTOs.Transactions.PendingTransactionListItemDto selectedTransaction)
        {
            return;
        }

        if (_viewModel is null)
        {
            return;
        }

        await _viewModel.OpenSecondWeightFromPendingAsync(selectedTransaction);
    }
}




//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Input;
//using System.Windows.Threading;
//using TruckMate.Presentation.Wpf.Common;
//using TruckMate.Presentation.Wpf.ViewModels.Operator;

//namespace TruckMate.Presentation.Wpf.Views.Operator.Pages;

//public partial class OperationPage : UserControl
//{
//    public OperationPage(OperationPageViewModel viewModel)
//    {
//        InitializeComponent();
//        DataContext = viewModel;

//        Loaded += OperationPage_Loaded;
//        IsVisibleChanged += OperationPage_IsVisibleChanged;

//        ViewLifecycle.RunOnLoaded(this, token => viewModel.InitializeAsync(token));
//        ViewLifecycle.DisposeDataContextOnUnloaded(this);
//    }

//    private void OperationPage_Loaded(object sender, RoutedEventArgs e)
//    {
//        FocusVehicleNumber();
//    }

//    private void OperationPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
//    {
//        if (IsVisible)
//            FocusVehicleNumber();
//    }

//    private void VehicleNumberTextBox_Loaded(object sender, RoutedEventArgs e)
//    {
//        FocusVehicleNumber();
//    }

//    private void FocusVehicleNumber()
//    {
//        Dispatcher.BeginInvoke(new Action(() =>
//        {
//            Keyboard.ClearFocus();

//            VehicleNumberTextBox.Focus();
//            Keyboard.Focus(VehicleNumberTextBox);

//            VehicleNumberTextBox.CaretIndex = VehicleNumberTextBox.Text?.Length ?? 0;
//        }), DispatcherPriority.ApplicationIdle);
//    }
//}
