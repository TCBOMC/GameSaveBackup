using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace GameSaveBackup.Converters;

public sealed class SelectionBorderBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool selected = value is bool b && b;
        return selected
            ? Application.Current.Resources["AccentFillColorDefaultBrush"] as Brush ?? new SolidColorBrush(Microsoft.UI.Colors.Blue)
            : Application.Current.Resources["CardStrokeColorDefaultBrush"] as Brush ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
}
