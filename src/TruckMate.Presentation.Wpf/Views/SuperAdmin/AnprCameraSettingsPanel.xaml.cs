using System;
using System.Windows;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

/// <summary>
/// Hosted by <see cref="SuperAdminSettingsView"/>; its DataContext is the <see cref="AnprCameraSettingsViewModel"/>.
/// The password box is bridged by code-behind because PasswordBox.Password cannot be data-bound.
/// </summary>
public partial class AnprCameraSettingsPanel : UserControl
{
    private AnprCameraSettingsViewModel? _viewModel;

    public AnprCameraSettingsPanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.PasswordClearRequested -= ClearPasswordBox;

        _viewModel = e.NewValue as AnprCameraSettingsViewModel;

        if (_viewModel is not null)
            _viewModel.PasswordClearRequested += ClearPasswordBox;
    }

    private void ClearPasswordBox()
    {
        if (Dispatcher.CheckAccess())
            ResetPassword();
        else
            Dispatcher.BeginInvoke(new Action(ResetPassword));
    }

    private void ResetPassword()
    {
        CameraPasswordBox.Password = string.Empty;
        _viewModel?.SetNewPassword(null);
    }

    private void CameraPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox passwordBox)
            _viewModel?.SetNewPassword(passwordBox.Password);
    }
}
