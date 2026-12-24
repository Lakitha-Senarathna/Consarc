using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TruckMate.Presentation.Wpf.ViewModels.Transactions;

namespace TruckMate.Presentation.Wpf.Views.Transactions;

public partial class SecondWeightWindow : Window
{
    private readonly DispatcherTimer _stabilityTimer;
    private readonly DispatcherTimer _autoCaptureTimer;

    private bool _isStable;
    private bool _isAutoCapturing;
    private bool _isReadyForManualSave;
    private CancellationTokenSource? _loadCts;

    private const int AutoCaptureSeconds = 3;
    private int _countdownRemaining;

    public SecondWeightWindow(SecondWeightViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        _stabilityTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _stabilityTimer.Tick += StabilityTimer_Tick;

        _autoCaptureTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _autoCaptureTimer.Tick += AutoCaptureTimer_Tick;

        Loaded += SecondWeightWindow_Loaded;
        Closing += SecondWeightWindow_Closing;
        Closed += SecondWeightWindow_Closed;
        DataContextChanged += SecondWeightWindow_DataContextChanged;
    }

    private async void SecondWeightWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyWorkingAreaBounds();
        AttachToViewModel();
        ResetUiState();
        _stabilityTimer.Start();

        if (DataContext is SecondWeightViewModel viewModel)
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();

            try
            {
                await viewModel.InitializeAsync(_loadCts.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
            }
        }
    }

    private void ApplyWorkingAreaBounds()
    {
        var workArea = SystemParameters.WorkArea;

        MaxWidth = workArea.Width - 20;
        MaxHeight = workArea.Height - 20;

        Width = Math.Min(1100, workArea.Width - 80);
        Height = Math.Min(640, workArea.Height - 80);

        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + (workArea.Height - Height) / 2;
    }

    /// <summary>
    /// Refuses every close path (X button, Escape, Alt+F4, programmatic Close) while a save is running. The scope and
    /// view model are only disposed from Closed, so a blocked close leaves the in-flight save untouched.
    /// </summary>
    private void SecondWeightWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (DataContext is SecondWeightViewModel { IsCloseBlocked: true } viewModel)
        {
            e.Cancel = true;
            viewModel.NotifyCloseBlocked();
        }
    }

    private void ViewModel_CloseRequested(object? sender, EventArgs e)
    {
        // Deferred so the save routine has fully finished (busy flag cleared, lock released) before closing.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsLoaded)
                Close();
        }), DispatcherPriority.Background);
    }

    private void SecondWeightWindow_Closed(object? sender, EventArgs e)
    {
        _stabilityTimer.Stop();
        _autoCaptureTimer.Stop();

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;

        _stabilityTimer.Tick -= StabilityTimer_Tick;
        _autoCaptureTimer.Tick -= AutoCaptureTimer_Tick;

        DetachFromViewModel();

        if (DataContext is IDisposable disposable)
            disposable.Dispose();

        Loaded -= SecondWeightWindow_Loaded;
        Closing -= SecondWeightWindow_Closing;
        Closed -= SecondWeightWindow_Closed;
        DataContextChanged -= SecondWeightWindow_DataContextChanged;
    }

    private void SecondWeightWindow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachFromViewModel(e.OldValue);
        AttachToViewModel(e.NewValue);
        ResetUiState();
    }

    private void AttachToViewModel(object? explicitContext = null)
    {
        if ((explicitContext ?? DataContext) is SecondWeightViewModel closeAware)
        {
            closeAware.CloseRequested -= ViewModel_CloseRequested;
            closeAware.CloseRequested += ViewModel_CloseRequested;
        }

        if ((explicitContext ?? DataContext) is INotifyPropertyChanged npc)
        {
            npc.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void DetachFromViewModel(object? explicitContext = null)
    {
        if ((explicitContext ?? DataContext) is SecondWeightViewModel closeAware)
            closeAware.CloseRequested -= ViewModel_CloseRequested;

        if ((explicitContext ?? DataContext) is INotifyPropertyChanged npc)
        {
            npc.PropertyChanged -= ViewModel_PropertyChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(SecondWeightViewModel.IsWeightStable), StringComparison.Ordinal) ||
            string.Equals(e.PropertyName, nameof(SecondWeightViewModel.IndicatorHealthStatus), StringComparison.Ordinal) ||
            string.Equals(e.PropertyName, nameof(SecondWeightViewModel.SaveReadinessMessage), StringComparison.Ordinal))
        {
            Dispatcher.BeginInvoke(new Action(UpdateCaptureStatus));
        }
    }

    private void StabilityTimer_Tick(object? sender, EventArgs e)
    {
        if (GetIsWeightStable())
        {
            SetStableState();

            if (!_isAutoCapturing && !_isReadyForManualSave)
            {
                StartAutoCapture();
            }
        }
        else
        {
            SetMotionState();
        }
    }

    private void UpdateCaptureStatus()
    {
        if (!GetIsWeightStable())
        {
            SetMotionState();
            return;
        }

        if (!_isAutoCapturing && DataContext is SecondWeightViewModel viewModel)
            AutoCaptureCountdownText.Text = viewModel.SaveReadinessMessage;
    }

    private void SetStableState()
    {
        if (_isStable)
            return;

        _isStable = true;
        StabilityText.Text = "Stable weight detected";
        StablePulseDot.Fill = TryFindResource("SuccessBrush") as Brush ?? Brushes.LimeGreen;

        var storyboard = FindResource("StablePulseStoryboard") as Storyboard;
        storyboard?.Begin(this, true);
    }

    private void SetMotionState()
    {
        _isStable = false;
        _isReadyForManualSave = false;

        StabilityText.Text = "Waiting for stable weight";
        StablePulseDot.Fill = TryFindResource("WarningBrush") as Brush ?? Brushes.Goldenrod;

        var storyboard = FindResource("StablePulseStoryboard") as Storyboard;
        storyboard?.Stop(this);

        StopAutoCapture(resetText: true);
    }

    private void StartAutoCapture()
    {
        _isAutoCapturing = true;
        _countdownRemaining = AutoCaptureSeconds;
        AutoCaptureCountdownText.Text = $"{_countdownRemaining}s";
        AutoCaptureProgressBar.Value = 0;
        _autoCaptureTimer.Start();
    }

    private void StopAutoCapture(bool resetText)
    {
        _isAutoCapturing = false;
        _autoCaptureTimer.Stop();
        AutoCaptureProgressBar.Value = 0;

        if (resetText)
        {
            AutoCaptureCountdownText.Text = "Manual Save";
        }
    }

    private void AutoCaptureTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isStable)
        {
            StopAutoCapture(resetText: true);
            return;
        }

        var elapsedSteps = AutoCaptureSeconds - _countdownRemaining + 1;
        AutoCaptureProgressBar.Value = elapsedSteps * (100.0 / AutoCaptureSeconds);

        _countdownRemaining--;
        AutoCaptureCountdownText.Text = _countdownRemaining > 0
            ? $"{_countdownRemaining}s"
            : GetCompletionReadinessText();

        if (_countdownRemaining > 0)
            return;

        _autoCaptureTimer.Stop();
        _isAutoCapturing = false;
        _isReadyForManualSave = true;
        AutoCaptureProgressBar.Value = 100;
        AutoCaptureCountdownText.Text = GetCompletionReadinessText();
    }

    private bool GetIsWeightStable()
    {
        return DataContext is SecondWeightViewModel vm && vm.IsWeightStable;
    }

    private string GetCompletionReadinessText()
    {
        return DataContext is SecondWeightViewModel viewModel
            ? viewModel.SaveReadinessMessage
            : "Waiting for transaction details";
    }

    private void ResetUiState()
    {
        _isStable = false;
        _isAutoCapturing = false;
        _isReadyForManualSave = false;

        StabilityText.Text = "Waiting for stable weight";
        StablePulseDot.Fill = TryFindResource("WarningBrush") as Brush ?? Brushes.Goldenrod;

        AutoCaptureProgressBar.Value = 0;
        AutoCaptureCountdownText.Text = "Manual Save";

        var storyboard = FindResource("StablePulseStoryboard") as Storyboard;
        storyboard?.Stop(this);
    }
}




//using System;
//using System.ComponentModel;
//using System.Reflection;
//using System.Windows;
//using System.Windows.Input;
//using System.Windows.Media;
//using System.Windows.Media.Animation;
//using System.Windows.Threading;
//using TruckMate.Presentation.Wpf.ViewModels.Transactions;

//namespace TruckMate.Presentation.Wpf.Views.Transactions;

//public partial class SecondWeightWindow : Window
//{
//    private readonly DispatcherTimer _stabilityTimer;
//    private readonly DispatcherTimer _autoCaptureTimer;

//    private bool _isStable;
//    private bool _isAutoCapturing;
//    private bool _isAutoSaveTriggered;
//    private CancellationTokenSource? _loadCts;

//    private const int AutoCaptureSeconds = 3;

//    private int _countdownRemaining;

//    public SecondWeightWindow(SecondWeightViewModel viewModel)
//    {
//        InitializeComponent();
//        DataContext = viewModel;

//        _stabilityTimer = new DispatcherTimer
//        {
//            Interval = TimeSpan.FromMilliseconds(250)
//        };
//        _stabilityTimer.Tick += StabilityTimer_Tick;

//        _autoCaptureTimer = new DispatcherTimer
//        {
//            Interval = TimeSpan.FromSeconds(1)
//        };
//        _autoCaptureTimer.Tick += AutoCaptureTimer_Tick;

//        Loaded += SecondWeightWindow_Loaded;
//        Closed += SecondWeightWindow_Closed;
//        DataContextChanged += SecondWeightWindow_DataContextChanged;
//    }

//    private async void SecondWeightWindow_Loaded(object sender, RoutedEventArgs e)
//    {
//        AttachToViewModel();
//        ResetUiState();
//        _stabilityTimer.Start();

//        if (DataContext is SecondWeightViewModel viewModel)
//        {
//            _loadCts?.Cancel();
//            _loadCts?.Dispose();
//            _loadCts = new CancellationTokenSource();

//            try
//            {
//                await viewModel.InitializeAsync(_loadCts.Token);
//            }
//            catch (OperationCanceledException)
//            {
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Trace.TraceError(ex.ToString());
//            }
//        }
//    }

//    private void SecondWeightWindow_Closed(object? sender, EventArgs e)
//    {
//        _stabilityTimer.Stop();
//        _autoCaptureTimer.Stop();
//        _loadCts?.Cancel();
//        _loadCts?.Dispose();
//        _loadCts = null;

//        _stabilityTimer.Tick -= StabilityTimer_Tick;
//        _autoCaptureTimer.Tick -= AutoCaptureTimer_Tick;

//        DetachFromViewModel();
//        if (DataContext is IDisposable disposable)
//            disposable.Dispose();

//        Loaded -= SecondWeightWindow_Loaded;
//        Closed -= SecondWeightWindow_Closed;
//        DataContextChanged -= SecondWeightWindow_DataContextChanged;
//    }

//    private void SecondWeightWindow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
//    {
//        DetachFromViewModel(e.OldValue);
//        AttachToViewModel(e.NewValue);
//        ResetUiState();
//    }

//    private void AttachToViewModel(object? explicitContext = null)
//    {
//        if ((explicitContext ?? DataContext) is INotifyPropertyChanged npc)
//        {
//            npc.PropertyChanged += ViewModel_PropertyChanged;
//        }
//    }

//    private void DetachFromViewModel(object? explicitContext = null)
//    {
//        if ((explicitContext ?? DataContext) is INotifyPropertyChanged npc)
//        {
//            npc.PropertyChanged -= ViewModel_PropertyChanged;
//        }
//    }

//    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
//    {
//        if (string.Equals(e.PropertyName, "IsWeightStable", StringComparison.Ordinal) ||
//            string.Equals(e.PropertyName, "IndicatorHealthStatus", StringComparison.Ordinal))
//        {
//            Dispatcher.BeginInvoke(new Action(EvaluateStableMetadata));
//        }
//    }

//    private void StabilityTimer_Tick(object? sender, EventArgs e)
//    {
//        if (GetBoolProperty("IsWeightStable"))
//        {
//            SetStableState();

//            if (!_isAutoCapturing && !_isAutoSaveTriggered)
//            {
//                StartAutoCapture();
//            }
//        }
//        else
//        {
//            SetMotionState();
//        }
//    }

//    private void EvaluateStableMetadata()
//    {
//        if (!GetBoolProperty("IsWeightStable"))
//            SetMotionState();
//    }

//    private void SetStableState()
//    {
//        if (_isStable)
//            return;

//        _isStable = true;
//        StabilityText.Text = "Stable weight detected";
//        StablePulseDot.Fill = TryFindResource("SuccessBrush") as Brush ?? Brushes.LimeGreen;

//        var storyboard = FindResource("StablePulseStoryboard") as Storyboard;
//        storyboard?.Begin(this, true);
//    }

//    private void SetMotionState()
//    {
//        _isStable = false;
//        _isAutoSaveTriggered = false;

//        StabilityText.Text = "Waiting for stable weight";
//        StablePulseDot.Fill = TryFindResource("WarningBrush") as Brush ?? Brushes.Goldenrod;

//        var storyboard = FindResource("StablePulseStoryboard") as Storyboard;
//        storyboard?.Stop(this);

//        StopAutoCapture(resetText: true);
//    }

//    private void StartAutoCapture()
//    {
//        _isAutoCapturing = true;
//        _countdownRemaining = AutoCaptureSeconds;
//        AutoCaptureCountdownText.Text = $"{_countdownRemaining}s";
//        AutoCaptureProgressBar.Value = 0;
//        _autoCaptureTimer.Start();
//    }

//    private void StopAutoCapture(bool resetText)
//    {
//        _isAutoCapturing = false;
//        _autoCaptureTimer.Stop();
//        AutoCaptureProgressBar.Value = 0;

//        if (resetText)
//        {
//            AutoCaptureCountdownText.Text = "Off";
//        }
//    }

//    private void AutoCaptureTimer_Tick(object? sender, EventArgs e)
//    {
//        if (!_isStable)
//        {
//            StopAutoCapture(resetText: true);
//            return;
//        }

//        var elapsedSteps = AutoCaptureSeconds - _countdownRemaining + 1;
//        AutoCaptureProgressBar.Value = elapsedSteps * (100.0 / AutoCaptureSeconds);

//        _countdownRemaining--;
//        AutoCaptureCountdownText.Text = _countdownRemaining > 0 ? $"{_countdownRemaining}s" : "Saving";

//        if (_countdownRemaining > 0)
//            return;

//        _autoCaptureTimer.Stop();
//        _isAutoCapturing = false;
//        _isAutoSaveTriggered = false;
//        AutoCaptureProgressBar.Value = 100;

//        TryExecuteSaveCommand();
//    }

//    private void TryExecuteSaveCommand()
//    {
//        var saveCommand = GetCommandProperty("SaveCommand");
//        if (saveCommand is null)
//            return;

//        if (saveCommand.CanExecute(null))
//        {
//            saveCommand.Execute(null);
//        }
//    }

//    private bool GetBoolProperty(string propertyName)
//    {
//        var context = DataContext;
//        if (context is null)
//            return false;

//        var property = context.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
//        return property?.GetValue(context) is true;
//    }

//    private ICommand? GetCommandProperty(string propertyName)
//    {
//        var context = DataContext;
//        if (context is null)
//            return null;

//        var property = context.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
//        return property?.GetValue(context) as ICommand;
//    }

//    private void ResetUiState()
//    {
//        _isStable = false;
//        _isAutoCapturing = false;
//        _isAutoSaveTriggered = false;

//        StabilityText.Text = "Waiting for stable weight";
//        StablePulseDot.Fill = TryFindResource("WarningBrush") as Brush ?? Brushes.Goldenrod;

//        AutoCaptureProgressBar.Value = 0;
//        AutoCaptureCountdownText.Text = "Off";

//        var storyboard = FindResource("StablePulseStoryboard") as Storyboard;
//        storyboard?.Stop(this);
//    }
//}
