using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TruckMate.Presentation.Wpf.ViewModels.Transactions;

namespace TruckMate.Presentation.Wpf.Views.Transactions;

public partial class FirstWeightWindow : Window
{
    private readonly DispatcherTimer _stabilityTimer;
    private readonly DispatcherTimer _autoCaptureTimer;

    private bool _isStable;
    private bool _isAutoCapturing;
    private bool _isReadyForManualSave;

    private const int AutoCaptureSeconds = 3;
    private int _countdownRemaining;

    public FirstWeightWindow(FirstWeightViewModel viewModel)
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

        Loaded += FirstWeightWindow_Loaded;
        Closing += FirstWeightWindow_Closing;
        Closed += FirstWeightWindow_Closed;
        DataContextChanged += FirstWeightWindow_DataContextChanged;

        Loaded += (_, _) =>
        {
            var workArea = SystemParameters.WorkArea;

            Width = Math.Min(1120, workArea.Width - 80);
            Height = Math.Min(650, workArea.Height - 80);

            Left = workArea.Left + (workArea.Width - Width) / 2;
            Top = workArea.Top + (workArea.Height - Height) / 2;
        };
    }

    private void FirstWeightWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyWorkingAreaBounds();
        AttachToViewModel();
        ResetUiState();
        _stabilityTimer.Start();
    }

    private void ApplyWorkingAreaBounds()
    {
        var workArea = SystemParameters.WorkArea;
        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;

        Width = Math.Min(1320, workArea.Width);
        Height = Math.Min(820, workArea.Height);
    }

    /// <summary>
    /// Refuses every close path (X button, Escape, Alt+F4, programmatic Close) while a save is running. The scope and
    /// view model are only disposed from Closed, so a blocked close leaves the in-flight save untouched.
    /// </summary>
    private void FirstWeightWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (DataContext is FirstWeightViewModel { IsCloseBlocked: true } viewModel)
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

    private void FirstWeightWindow_Closed(object? sender, EventArgs e)
    {
        _stabilityTimer.Stop();
        _autoCaptureTimer.Stop();

        _stabilityTimer.Tick -= StabilityTimer_Tick;
        _autoCaptureTimer.Tick -= AutoCaptureTimer_Tick;

        DetachFromViewModel();

        //By Nimesh because OperationPageViewModel already disposes:
        //if (DataContext is IDisposable disposable)
        //    disposable.Dispose();

        Loaded -= FirstWeightWindow_Loaded;
        Closing -= FirstWeightWindow_Closing;
        Closed -= FirstWeightWindow_Closed;
        DataContextChanged -= FirstWeightWindow_DataContextChanged;
    }

    private void FirstWeightWindow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachFromViewModel(e.OldValue);
        AttachToViewModel(e.NewValue);
        ResetUiState();
    }

    private void AttachToViewModel(object? explicitContext = null)
    {
        if ((explicitContext ?? DataContext) is FirstWeightViewModel closeAware)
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
        if ((explicitContext ?? DataContext) is FirstWeightViewModel closeAware)
            closeAware.CloseRequested -= ViewModel_CloseRequested;

        if ((explicitContext ?? DataContext) is INotifyPropertyChanged npc)
        {
            npc.PropertyChanged -= ViewModel_PropertyChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(FirstWeightViewModel.IsWeightStable), StringComparison.Ordinal) ||
            string.Equals(e.PropertyName, nameof(FirstWeightViewModel.IndicatorHealthStatus), StringComparison.Ordinal))
        {
            Dispatcher.BeginInvoke(new Action(EvaluateStableMetadata));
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

    private void EvaluateStableMetadata()
    {
        if (!GetIsWeightStable())
            SetMotionState();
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
            : "Ready (Manual Save)";

        if (_countdownRemaining > 0)
            return;

        _autoCaptureTimer.Stop();
        _isAutoCapturing = false;
        _isReadyForManualSave = true;
        AutoCaptureProgressBar.Value = 100;
        AutoCaptureCountdownText.Text = "Ready (Manual Save)";
    }

    private bool GetIsWeightStable()
    {
        return DataContext is FirstWeightViewModel vm && vm.IsWeightStable;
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

//public partial class FirstWeightWindow : Window
//{
//    private readonly DispatcherTimer _stabilityTimer;
//    private readonly DispatcherTimer _autoCaptureTimer;

//    private bool _isStable;
//    private bool _isAutoCapturing;
//    private bool _isAutoSaveTriggered;

//    private const int AutoCaptureSeconds = 3;

//    private int _countdownRemaining;

//    public FirstWeightWindow(FirstWeightViewModel viewModel)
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

//        Loaded += FirstWeightWindow_Loaded;
//        Closed += FirstWeightWindow_Closed;
//        DataContextChanged += FirstWeightWindow_DataContextChanged;
//    }

//    private void FirstWeightWindow_Loaded(object sender, RoutedEventArgs e)
//    {
//        AttachToViewModel();
//        ResetUiState();
//        _stabilityTimer.Start();
//    }

//    private void FirstWeightWindow_Closed(object? sender, EventArgs e)
//    {
//        _stabilityTimer.Stop();
//        _autoCaptureTimer.Stop();

//        _stabilityTimer.Tick -= StabilityTimer_Tick;
//        _autoCaptureTimer.Tick -= AutoCaptureTimer_Tick;

//        DetachFromViewModel();
//        if (DataContext is IDisposable disposable)
//            disposable.Dispose();

//        Loaded -= FirstWeightWindow_Loaded;
//        Closed -= FirstWeightWindow_Closed;
//        DataContextChanged -= FirstWeightWindow_DataContextChanged;
//    }

//    private void FirstWeightWindow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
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
//        AutoCaptureCountdownText.Text = _countdownRemaining > 0 ? $"{_countdownRemaining}s" : "Capturing";

//        if (_countdownRemaining > 0)
//            return;

//        _autoCaptureTimer.Stop();
//        _isAutoCapturing = false;
//        _isAutoSaveTriggered = false;
//        AutoCaptureProgressBar.Value = 100;
//        AutoCaptureCountdownText.Text = "Saving";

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
