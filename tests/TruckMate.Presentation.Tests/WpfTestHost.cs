using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Tests;

/// <summary>
/// One shared STA thread with a WPF <see cref="Application"/> (WPF allows a single Application per process) and the real
/// TruckMate theme resources. Every UI test is marshalled onto this thread, so tests are serialised and behave like the
/// real dispatcher.
/// </summary>
internal sealed class TestApplication : System.Windows.Application
{
}

internal static class WpfTestHost
{
    private static readonly object Sync = new();
    private static Dispatcher? _dispatcher;

    public static Dispatcher Dispatcher
    {
        get
        {
            lock (Sync)
            {
                return _dispatcher ??= Start();
            }
        }
    }

    private static Dispatcher Start()
    {
        var ready = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                // A plain Application, NEVER the real TruckMate App: App.OnStartup connects to the configured database, starts
                // the background workers and the indicator, and a test must never do that. The theme resources are merged
                // from the same files App.xaml merges.
                var app = new TestApplication();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                app.Resources.Add("BooleanToVisibilityConverter", new System.Windows.Controls.BooleanToVisibilityConverter());
                app.Resources.Add("BoolToSelectedTagConverter", new BoolToSelectedTagConverter());
                foreach (var dictionary in new[]
                         {
                             "Themes/Light/Colors.Light.xaml",
                             "Themes/Light/Brushes.Light.xaml",
                             "Themes/Controls.xaml",
                             "Themes/OperatorTheme.xaml"
                         })
                {
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri($"pack://application:,,,/TruckMate.Presentation.Wpf;component/{dictionary}", UriKind.Absolute)
                    });
                }

                dispatcher = Dispatcher.CurrentDispatcher;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                ready.Set();
            }

            if (failure is null)
                Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "WpfTestHost"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        ready.Wait();
        if (failure is not null)
            throw new InvalidOperationException("The WPF test host could not start.", failure);

        return dispatcher!;
    }

    public static async Task RunAsync(Func<Task> test)
    {
        var task = await Dispatcher.InvokeAsync(test);
        await task;
    }

    public static Task RunAsync(Action test) => RunAsync(() =>
    {
        test();
        return Task.CompletedTask;
    });

    /// <summary>Lets everything that is already queued on the dispatcher run.</summary>
    public static async Task DrainAsync()
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Lays the element out at a fixed size and writes a PNG when ANPR_UI_SNAPSHOT_DIR is set (for visual review).</summary>
    public static void SnapshotIfRequested(FrameworkElement element, string name, double width = 1100, double height = 760)
    {
        var directory = Environment.GetEnvironmentVariable("ANPR_UI_SNAPSHOT_DIR");
        if (string.IsNullOrWhiteSpace(directory))
            return;

        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var context = background.RenderOpen())
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));

        bitmap.Render(background);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        Directory.CreateDirectory(directory);
        using var stream = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(stream);
    }
}
