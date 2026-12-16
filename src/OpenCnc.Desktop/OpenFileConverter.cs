using System.Globalization;
using System.Windows.Data;

namespace OpenCnc.Desktop;

// Track the loaded document separately from list selection. Selecting a row opens it again.
public sealed class OpenFileConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [string path, string open] && path.Length > 0 && path.Equals(open, StringComparison.OrdinalIgnoreCase);

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
