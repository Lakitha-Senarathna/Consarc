using System.Windows;

namespace TruckMate.Presentation.Wpf.Services;

public sealed class DialogService
{
    public void ShowInfo(string message, string title = "Information")
    {
        Show(message, title, MessageBoxImage.Information);
    }

    public void ShowError(string message, string title = "Error")
    {
        Show(message, title, MessageBoxImage.Error);
    }

    public void ShowWarning(string message, string title = "Warning")
    {
        Show(message, title, MessageBoxImage.Warning);
    }

    public bool Confirm(string message, string title = "Confirm")
    {
        if (!CanShowDialog())
            return false;

        return MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    /// <summary>
    /// Asks for one line of text in a small modal dialog. Returns null when the user cancels, enters nothing, or no window
    /// is visible (so tests and headless runs never block).
    /// </summary>
    public string? PromptText(string message, string title, string? initialValue = null)
    {
        if (!CanShowDialog())
            return null;

        var input = new System.Windows.Controls.TextBox
        {
            Text = initialValue ?? string.Empty,
            Margin = new Thickness(0, 10, 0, 14),
            Padding = new Thickness(6, 4, 6, 4),
            MinWidth = 320
        };

        var ok = new System.Windows.Controls.Button { Content = "OK", Width = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", Width = 90, IsCancel = true };
        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
        panel.Children.Add(input);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = title,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Owner = System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive)
                    ?? System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsVisible)
        };

        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };

        var accepted = window.ShowDialog() == true;
        var text = input.Text?.Trim();
        return accepted && !string.IsNullOrWhiteSpace(text) ? text : null;
    }

    /// <summary>
    /// Lets the user pick one entry from a short list in a modal dialog. Returns the index, or null when cancelled or when no
    /// window is visible (so tests and headless runs never block).
    /// </summary>
    public int? Choose(string message, string title, IReadOnlyList<string> options)
    {
        if (options.Count == 0 || !CanShowDialog())
            return null;

        var list = new System.Windows.Controls.ListBox { MinWidth = 520, MaxHeight = 220, Margin = new Thickness(0, 10, 0, 14) };
        foreach (var option in options)
            list.Items.Add(option);
        list.SelectedIndex = -1;

        var ok = new System.Windows.Controls.Button { Content = "Continue", Width = 100, IsDefault = true, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", Width = 90, IsCancel = true };
        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 });
        panel.Children.Add(list);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = title,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Owner = System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive)
                    ?? System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsVisible)
        };

        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedIndex >= 0;
        ok.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true && list.SelectedIndex >= 0 ? list.SelectedIndex : null;
    }

    private static void Show(string message, string title, MessageBoxImage icon)
    {
        if (!CanShowDialog())
            return;

        MessageBox.Show(message, title, MessageBoxButton.OK, icon);
    }

    private static bool CanShowDialog()
    {
        var app = System.Windows.Application.Current;
        if (app is null)
            return false;

        return app.Windows.OfType<Window>().Any(x => x.IsVisible);
    }
}
