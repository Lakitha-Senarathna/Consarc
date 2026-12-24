using System.Windows.Controls;
using System.Windows.Input;
using TruckMate.Presentation.Wpf.ViewModels.Shared;

namespace TruckMate.Presentation.Wpf.Views.Shared;

public partial class BagManagementView : UserControl
{
    public BagManagementView()
    {
        InitializeComponent();
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is BagManagementViewModel { IsEditorOpen: true } viewModel)
        {
            viewModel.CancelEditCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is BagManagementViewModel { IsEditorOpen: true } viewModel)
        {
            viewModel.CancelEditCommand.Execute(null);
        }
    }
}
