using System.Windows;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminErpIntegrationView : UserControl
{
    public SuperAdminErpIntegrationView(SuperAdminErpIntegrationViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.PlainApiKey) && string.IsNullOrEmpty(viewModel.PlainApiKey))
                ApiKeyPasswordBox.Clear();

            if (args.PropertyName == nameof(viewModel.PlainOdooCredential) && string.IsNullOrEmpty(viewModel.PlainOdooCredential))
            {
                SupplierOdooCredentialPasswordBox.Clear();
                MaterialOdooCredentialPasswordBox.Clear();
            }
        };
        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.LoadAsync();
        });
    }

    private void ApiKeyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SuperAdminErpIntegrationViewModel viewModel &&
            sender is PasswordBox passwordBox)
        {
            viewModel.SetApiKey(passwordBox.Password);
        }
    }

    private void OdooCredentialPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SuperAdminErpIntegrationViewModel viewModel &&
            sender is PasswordBox passwordBox)
        {
            viewModel.SetOdooCredential(passwordBox.Password);
        }
    }
}
