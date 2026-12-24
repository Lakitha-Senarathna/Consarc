using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;
using TruckMate.Presentation.Wpf.Views.Shared;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminGatePassErpView : UserControl
{
    private readonly Func<ErpSyncMonitorView> _monitorFactory;
    private CancellationTokenSource? _monitorCts;

    public SuperAdminGatePassErpView(SuperAdminGatePassErpViewModel viewModel, Func<ErpSyncMonitorView> monitorFactory)
    {
        _monitorFactory = monitorFactory ?? throw new ArgumentNullException(nameof(monitorFactory));

        InitializeComponent();
        DataContext = viewModel;

        // The typed key lives only in this PasswordBox and in the view model's private field.
        viewModel.TypedApiKeyCleared += () => ApiKeyPasswordBox.Clear();

        ViewLifecycle.RunOnLoaded(this, async token =>
        {
            token.ThrowIfCancellationRequested();
            await viewModel.LoadAsync(token);
        });

        Unloaded += (_, _) => CancelMonitor();
    }

    private void ApiKeyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SuperAdminGatePassErpViewModel viewModel && sender is PasswordBox passwordBox)
            viewModel.SetApiKey(passwordBox.Password);
    }

    // The Sync Monitor is created from the DI factory (it gets its own scope, disposed when the view unloads) every time its
    // tab is opened, and removed when the tab is left, so it never runs on a disposed scope.
    private async void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selectors inside the tabs (combo boxes, grids) bubble their own SelectionChanged here.
        if (!ReferenceEquals(e.OriginalSource, MainTabs) || MonitorHost is null)
            return;

        if (ReferenceEquals(MainTabs.SelectedItem, MonitorTab))
            await ShowMonitorAsync();
        else
            HideMonitor();
    }

    private async Task ShowMonitorAsync()
    {
        HideMonitor();
        _monitorCts = new CancellationTokenSource();
        var token = _monitorCts.Token;

        try
        {
            var view = _monitorFactory();
            view.ShowTitle = false;
            MonitorHost.Content = view;

            if (view.DataContext is IAsyncInitializable initializable)
                await initializable.InitializeAsync(token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
            MonitorHost.Content = new TextBlock
            {
                Text = "The Sync Monitor could not be opened. The error was written to the diagnostics log.",
                Margin = new Thickness(12),
                Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush")
            };
        }
    }

    private void HideMonitor()
    {
        CancelMonitor();
        if (MonitorHost is not null)
            MonitorHost.Content = null;
    }

    private void CancelMonitor()
    {
        _monitorCts?.Cancel();
        _monitorCts?.Dispose();
        _monitorCts = null;
    }

    private async void LoadSample_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SuperAdminGatePassErpViewModel viewModel)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Load a sample GET response",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            await viewModel.LoadSampleFromFileAsync(dialog.FileName);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }
    }

    // A grid inside the page's ScrollViewer must not swallow the mouse wheel: pass it on to the parent.
    private void NestedScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not FrameworkElement element || element.Parent is not UIElement parent)
            return;

        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent,
            Source = sender
        });
    }
}
