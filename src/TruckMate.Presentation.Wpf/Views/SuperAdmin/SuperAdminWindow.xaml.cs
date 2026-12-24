using System;
using System.Windows;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Wpf.Views.SuperAdmin;

public partial class SuperAdminWindow : Window
{
    private readonly ThemeService _themeService;

    public SuperAdminWindow(SuperAdminWindowViewModel viewModel,
                            ThemeService themeService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _themeService = themeService;

        Loaded += SuperAdminWindow_Loaded;
    }

    private void SuperAdminWindow_Loaded(object sender, RoutedEventArgs e)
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

        if (WindowState == WindowState.Normal)
        {
            Width = Math.Min(1420, workArea.Width * 0.9);
            Height = Math.Min(840, workArea.Height * 0.9);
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
