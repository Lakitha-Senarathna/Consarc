using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminOperatorsView : UserControl
{
    public AdminOperatorsView(AdminOperatorsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.RequestClearPasswords += () =>
        {
            if (CreatePasswordBox != null)
                CreatePasswordBox.Password = string.Empty;
            if (ResetPasswordBox != null)
                ResetPasswordBox.Password = string.Empty;
        };

        ViewLifecycle.RunOnLoaded(this, token => viewModel.InitializeAsync(token));
        ViewLifecycle.DisposeDataContextOnUnloaded(this);
    }

    private void CreatePasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is AdminOperatorsViewModel viewModel &&
            sender is PasswordBox passwordBox)
        {
            viewModel.NewPassword = passwordBox.Password;
        }
    }

    private void ResetPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is AdminOperatorsViewModel viewModel &&
            sender is PasswordBox passwordBox)
        {
            viewModel.ResetPasswordText = passwordBox.Password;
        }
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is AdminOperatorsViewModel viewModel)
        {
            if (viewModel.IsCreateModalOpen)
            {
                viewModel.CloseCreateModalCommand.Execute(null);
                e.Handled = true;
            }
            else if (viewModel.IsResetPasswordModalOpen)
            {
                viewModel.CloseResetPasswordModalCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is AdminOperatorsViewModel viewModel)
        {
            if (viewModel.IsCreateModalOpen)
            {
                viewModel.CloseCreateModalCommand.Execute(null);
            }
            else if (viewModel.IsResetPasswordModalOpen)
            {
                viewModel.CloseResetPasswordModalCommand.Execute(null);
            }
        }
    }
}
