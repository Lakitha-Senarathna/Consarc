using System.Windows;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Audit;

namespace TruckMate.Presentation.Wpf.Views.Audit;

public partial class AuditWindow : Window
{
    private readonly ThemeService _themeService;

    public AuditWindow(
        AuditWindowViewModel viewModel,
        ThemeService themeService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _themeService = themeService;

        Loaded += AuditWindow_Loaded;
    }

    private void AuditWindow_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateThemeIcon();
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