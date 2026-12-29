using System;
using System.Windows;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

/// <summary>
/// Hosted by <see cref="SuperAdminSettingsView"/>; its DataContext is the <see cref="AnprCameraSettingsViewModel"/>.
/// The password boxes are bridged by code-behind because PasswordBox.Password cannot be data-bound.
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
        {
            _viewModel.PasswordClearRequested -= ClearFrontPasswordBox;
            _viewModel.BackCamera.PasswordClearRequested -= ClearBackPasswordBox;
        }

        _viewModel = e.NewValue as AnprCameraSettingsViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PasswordClearRequested += ClearFrontPasswordBox;
            _viewModel.BackCamera.PasswordClearRequested += ClearBackPasswordBox;
        }
    }

    private void ClearFrontPasswordBox()
    {
        if (Dispatcher.CheckAccess())
            ResetFrontPassword();
        else
            Dispatcher.BeginInvoke(new Action(ResetFrontPassword));
    }

    private void ClearBackPasswordBox()
    {
        if (Dispatcher.CheckAccess())
            ResetBackPassword();
        else
            Dispatcher.BeginInvoke(new Action(ResetBackPassword));
    }

    private void ResetFrontPassword()
    {
        CameraPasswordBox.Password = string.Empty;
        _viewModel?.SetNewPassword(null);
    }

    private void ResetBackPassword()
    {
        BackCameraPasswordBox.Password = string.Empty;
        _viewModel?.BackCamera.SetNewPassword(null);
    }

    private void CameraPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox passwordBox)
            _viewModel?.SetNewPassword(passwordBox.Password);
    }

    private void BackCameraPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox passwordBox)
            _viewModel?.BackCamera.SetNewPassword(passwordBox.Password);
    }
}
