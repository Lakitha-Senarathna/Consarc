using System;
using System.Windows;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Admin;

namespace TruckMate.Presentation.Wpf.Views.Admin;

public partial class AdminWindow : Window
{
    private readonly ThemeService _themeService;

    public AdminWindow(AdminWindowViewModel viewModel,
                       ThemeService themeService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _themeService = themeService;

        Loaded += AdminWindow_Loaded;
    }

    private void AdminWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyDefaultRestoredBounds();
        UpdateThemeIcon();
    }

    /// <summary>
    /// Configures sensible default dimensions when the window is in the Normal (restored) state.
    /// Does not restrict MaxWidth/MaxHeight or override Width/Height when Maximized.
    /// </summary>
    private void ApplyDefaultRestoredBounds()
    {
        var workArea = SystemParameters.WorkArea;

        // Sensible default restored size
        if (WindowState == WindowState.Normal)
        {
            Width = Math.Min(1380, workArea.Width * 0.9);
            Height = Math.Min(820, workArea.Height * 0.9);
        }
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _themeService.ToggleTheme();
        UpdateThemeIcon();
    }

    private void UpdateThemeIcon()
    {
        ThemeToggleButton.Content =
            _themeService.CurrentTheme == AppTheme.Dark ? "☀" : "🌙";
    }
}
