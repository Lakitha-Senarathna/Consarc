using System.Windows;
using System.Windows.Controls;

namespace TruckMate.Presentation.Wpf.Common;

public static class ViewLifecycle
{
    public static void RunOnLoaded(
        FrameworkElement element,
        Func<CancellationToken, Task> initializeAsync,
        Action<Exception>? onException = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(initializeAsync);

        CancellationTokenSource? cts = null;

        async void Loaded(object sender, RoutedEventArgs e)
        {
            cts?.Cancel();
            cts?.Dispose();
            cts = new CancellationTokenSource();

            try
            {
                await initializeAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                onException?.Invoke(ex);
            }
        }

        void Unloaded(object sender, RoutedEventArgs e)
        {
            cts?.Cancel();
        }

        element.Loaded += Loaded;
        element.Unloaded += Unloaded;
    }

    public static void DisposeDataContextOnUnloaded(UserControl view)
    {
        view.Unloaded += (_, _) =>
        {
            if (view.DataContext is IDisposable disposable)
                disposable.Dispose();
        };
    }
}
