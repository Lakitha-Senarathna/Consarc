using System;
using System.Globalization;
using System.Windows.Data;

namespace TruckMate.Presentation.Wpf.Common;

public sealed class BoolToSelectedTagConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is true ? "Selected" : "Normal";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}