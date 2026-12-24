using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class UserManagementView : UserControl
{
    public UserManagementView(UserManagementViewModel viewModel)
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

        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.LoadAsync();
        });
    }

    private void CreatePasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is UserManagementViewModel viewModel &&
            sender is PasswordBox passwordBox)
        {
            viewModel.NewPassword = passwordBox.Password;
        }
    }

    private void ResetPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is UserManagementViewModel viewModel &&
            sender is PasswordBox passwordBox)
        {
            viewModel.ResetPasswordText = passwordBox.Password;
        }
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is UserManagementViewModel viewModel)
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
        if (DataContext is UserManagementViewModel viewModel)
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
