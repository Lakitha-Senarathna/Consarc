using System.Windows;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.ViewModels.Shared;

namespace TruckMate.Presentation.Wpf.Views.Shared;

public partial class ErpSyncMonitorView : UserControl
{
    public ErpSyncMonitorView(ErpSyncMonitorViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    /// <summary>Hides the page title when the monitor is embedded in another page (the Super Admin ERP screen).</summary>
    public bool ShowTitle
    {
        get => TitleText.Visibility == Visibility.Visible;
        set => TitleText.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyPayload_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ErpSyncMonitorViewModel vm && !string.IsNullOrEmpty(vm.PayloadPreview))
        {
            Clipboard.SetText(vm.PayloadPreview);
        }
    }

    private void CopyProfile_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ErpSyncMonitorViewModel vm && !string.IsNullOrEmpty(vm.ProfilePreview))
        {
            Clipboard.SetText(vm.ProfilePreview);
        }
    }

    private void CopyResponse_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ErpSyncMonitorViewModel vm && !string.IsNullOrEmpty(vm.ResponsePreview))
        {
            Clipboard.SetText(vm.ResponsePreview);
        }
    }
}
