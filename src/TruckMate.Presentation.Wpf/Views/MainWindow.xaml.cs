using System.Windows;
using TruckMate.Presentation.Wpf.ViewModels;

namespace TruckMate.Presentation.Wpf.Views;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}