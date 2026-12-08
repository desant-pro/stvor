using System.Globalization;
using System.Windows;
using System.Windows.Data;
namespace GidrNext;
public sealed class NumberConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is double d ? d.ToString("R",CultureInfo.InvariantCulture) : value?.ToString() ?? "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.Trim() ?? "";
        if (string.IsNullOrEmpty(text) && targetType == typeof(double?)) return null!;
        if (!double.TryParse(text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var n) || !double.IsFinite(n)) throw new FormatException("Введите число. Десятичный знак — точка или запятая; разделители тысяч не допускаются.");
        return n;
    }
}
