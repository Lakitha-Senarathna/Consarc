using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TruckMate.Presentation.Wpf.Views;

/// <summary>
/// A small, code-only window shown while the database is prepared at start-up (first start: LocalDB instance check, database
/// creation, migrations). It keeps the application visibly alive instead of showing nothing for several seconds.
/// </summary>
public sealed class StartupProgressWindow : Window
{
    public StartupProgressWindow()
    {
        Title = "TruckMate";
        Width = 460;
        Height = 150;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x13, 0x22));
        ShowInTaskbar = true;

        var panel = new StackPanel { Margin = new Thickness(28, 24, 28, 24), VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = "TruckMate Consarc",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Preparing the database. The first start can take up to a minute.",
            Margin = new Thickness(0, 6, 0, 14),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xD2, 0xE5))
        });
        panel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 6 });

        Content = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2B, 0x6C, 0xE6)),
            BorderThickness = new Thickness(1),
            Child = panel
        };
    }
}
