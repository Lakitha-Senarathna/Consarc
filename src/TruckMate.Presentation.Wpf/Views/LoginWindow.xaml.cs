using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels;

namespace TruckMate.Presentation.Wpf.Views;

public partial class LoginWindow : Window
{
    private readonly DispatcherTimer _messageTimer;
    private readonly DispatcherTimer _cursorTimer;
    private readonly ThemeService _themeService;

    private readonly string[] _messages =
    {
        "Secure weighbridge operations",
        "Fast ticketing and reporting",
        "Reliable operator workflow",
        "Built for industrial performance",
        "Smooth control for daily transactions"
    };

    private int _messageIndex;
    private bool _isTyping;

    public LoginWindow(LoginViewModel viewModel, ThemeService themeService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _themeService = themeService;

        _messageTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _messageTimer.Tick += MessageTimer_Tick;

        _cursorTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _cursorTimer.Tick += CursorTimer_Tick;

        Loaded += LoginWindow_Loaded;
        Closed += LoginWindow_Closed;
    }

    private async void LoginWindow_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateThemeToggleIcon();
        _cursorTimer.Start();
        await StartTypingAnimationAsync(_messages[_messageIndex]);
        _messageTimer.Start();
    }

    private void LoginWindow_Closed(object? sender, EventArgs e)
    {
        _messageTimer.Stop();
        _cursorTimer.Stop();

        _messageTimer.Tick -= MessageTimer_Tick;
        _cursorTimer.Tick -= CursorTimer_Tick;

        Loaded -= LoginWindow_Loaded;
        Closed -= LoginWindow_Closed;
    }

    private async void MessageTimer_Tick(object? sender, EventArgs e)
    {
        if (_isTyping)
            return;

        _messageIndex = (_messageIndex + 1) % _messages.Length;

        var fadeOut = new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(160));
        AnimatedMessageText.BeginAnimation(OpacityProperty, fadeOut);

        await Task.Delay(180);

        AnimatedMessageText.Text = string.Empty;

        var fadeIn = new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(200));
        AnimatedMessageText.BeginAnimation(OpacityProperty, fadeIn);

        await StartTypingAnimationAsync(_messages[_messageIndex]);
    }

    private async Task StartTypingAnimationAsync(string message)
    {
        _isTyping = true;
        AnimatedMessageText.Text = string.Empty;

        foreach (var character in message)
        {
            AnimatedMessageText.Text += character;
            await Task.Delay(38);
        }

        _isTyping = false;
    }

    private void CursorTimer_Tick(object? sender, EventArgs e)
    {
        TypingCursor.Visibility = TypingCursor.Visibility == Visibility.Visible
            ? Visibility.Hidden
            : Visibility.Visible;
    }

    private void PasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel vm)
        {
            vm.Password = PasswordBox.Password;
        }
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _themeService.ToggleTheme();
        UpdateThemeToggleIcon();
    }

    private void UpdateThemeToggleIcon()
    {
        ThemeToggleButton.Content = _themeService.CurrentTheme == AppTheme.Dark ? "☀" : "🌙";
    }

}
