using System;
using System.Linq;
using System.Windows;

namespace TruckMate.Presentation.Wpf.Services;

public enum AppTheme
{
    Light,
    Dark
}

public sealed class ThemeService
{
    public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

    public void ApplyTheme(AppTheme theme)
    {
        var app = System.Windows.Application.Current;
        if (app is null)
            return;

        var themeDictionaries = app.Resources.MergedDictionaries
            .Where(d => d.Source is not null &&
                        (d.Source.OriginalString.Contains("Themes/Light/")
                         || d.Source.OriginalString.Contains("Themes/Dark/")))
            .ToList();

        foreach (var dictionary in themeDictionaries)
        {
            app.Resources.MergedDictionaries.Remove(dictionary);
        }

        if (theme == AppTheme.Dark)
        {
            app.Resources.MergedDictionaries.Insert(0, new ResourceDictionary
            {
                Source = new Uri("Themes/Dark/Colors.Dark.xaml", UriKind.Relative)
            });

            app.Resources.MergedDictionaries.Insert(1, new ResourceDictionary
            {
                Source = new Uri("Themes/Dark/Brushes.Dark.xaml", UriKind.Relative)
            });
        }
        else
        {
            app.Resources.MergedDictionaries.Insert(0, new ResourceDictionary
            {
                Source = new Uri("Themes/Light/Colors.Light.xaml", UriKind.Relative)
            });

            app.Resources.MergedDictionaries.Insert(1, new ResourceDictionary
            {
                Source = new Uri("Themes/Light/Brushes.Light.xaml", UriKind.Relative)
            });
        }

        CurrentTheme = theme;
    }

    public void ToggleTheme()
    {
        ApplyTheme(CurrentTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);
    }
}