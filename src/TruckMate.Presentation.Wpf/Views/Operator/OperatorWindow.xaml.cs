using System;
using System.Windows;
using System.Windows.Controls;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Operator;

namespace TruckMate.Presentation.Wpf.Views.Operator;

public partial class OperatorWindow : Window
{
    private readonly ThemeService _themeService;

    public OperatorWindow(OperatorViewModel viewModel,
                          ThemeService themeService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _themeService = themeService;

        Loaded += OperatorWindow_Loaded;
    }

    private void OperatorWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyDefaultRestoredBounds();
        UpdateThemeToggleIcon();
    }

    /// <summary>
    /// Configures sensible default dimensions when the window is in the Normal (restored) state.
    /// Does not restrict MaxWidth/MaxHeight or override Width/Height when Maximized.
    /// </summary>
    private void ApplyDefaultRestoredBounds()
    {
        var workArea = SystemParameters.WorkArea;

        if (WindowState == WindowState.Normal)
        {
            Width = Math.Min(1450, workArea.Width * 0.9);
            Height = Math.Min(860, workArea.Height * 0.9);
        }
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _themeService.ToggleTheme();
        UpdateThemeToggleIcon();
    }

    private void TopNavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            button.BringIntoView();
    }

    private void UpdateThemeToggleIcon()
    {
        ThemeToggleButton.Content =
            _themeService.CurrentTheme == AppTheme.Dark ? "☀" : "🌙";
    }
}
