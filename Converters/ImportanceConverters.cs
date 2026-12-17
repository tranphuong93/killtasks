using System.Globalization;
using System.Windows;
using System.Windows.Data;
using KillTask.Core.Models;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace KillTask.Converters;

public sealed class ImportanceToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is ImportanceLevel level
            ? level switch
            {
                ImportanceLevel.MustNotKill => new SolidColorBrush(Color.FromRgb(254, 226, 226)),
                ImportanceLevel.ShouldNotKill => new SolidColorBrush(Color.FromRgb(254, 243, 199)),
                _ => new SolidColorBrush(Color.FromRgb(220, 252, 231))
            }
            : System.Windows.Media.Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ImportanceToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is ImportanceLevel level
            ? level switch
            {
                ImportanceLevel.MustNotKill => new SolidColorBrush(Color.FromRgb(185, 28, 28)),
                ImportanceLevel.ShouldNotKill => new SolidColorBrush(Color.FromRgb(180, 83, 9)),
                _ => new SolidColorBrush(Color.FromRgb(21, 128, 61))
            }
            : System.Windows.Media.Brushes.Black;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ImportanceToBorderConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is ImportanceLevel level
            ? level switch
            {
                ImportanceLevel.MustNotKill => new SolidColorBrush(Color.FromRgb(252, 165, 165)),
                ImportanceLevel.ShouldNotKill => new SolidColorBrush(Color.FromRgb(252, 211, 77)),
                _ => new SolidColorBrush(Color.FromRgb(134, 239, 172))
            }
            : System.Windows.Media.Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s && !string.IsNullOrWhiteSpace(s) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class StringNotEmptyToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s && !string.IsNullOrWhiteSpace(s);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class SeverityToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DiagnosticSeverity sev
            ? sev switch
            {
                DiagnosticSeverity.Critical => new SolidColorBrush(Color.FromRgb(254, 226, 226)),
                DiagnosticSeverity.Warning => new SolidColorBrush(Color.FromRgb(254, 243, 199)),
                _ => new SolidColorBrush(Color.FromRgb(219, 234, 254))
            }
            : System.Windows.Media.Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class SeverityToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DiagnosticSeverity sev
            ? sev switch
            {
                DiagnosticSeverity.Critical => new SolidColorBrush(Color.FromRgb(185, 28, 28)),
                DiagnosticSeverity.Warning => new SolidColorBrush(Color.FromRgb(180, 83, 9)),
                _ => new SolidColorBrush(Color.FromRgb(29, 78, 216))
            }
            : System.Windows.Media.Brushes.Black;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class SeverityToBorderConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is DiagnosticSeverity sev
            ? sev switch
            {
                DiagnosticSeverity.Critical => new SolidColorBrush(Color.FromRgb(252, 165, 165)),
                DiagnosticSeverity.Warning => new SolidColorBrush(Color.FromRgb(252, 211, 77)),
                _ => new SolidColorBrush(Color.FromRgb(147, 197, 253))
            }
            : System.Windows.Media.Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
