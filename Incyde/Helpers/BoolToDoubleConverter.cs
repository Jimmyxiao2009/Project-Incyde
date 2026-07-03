using System;
using System.Globalization;
using Windows.UI.Xaml.Data;

namespace Incyde.Helpers
{
    /// <summary>
    /// bool → double。ConverterParameter 形如 "true值|false值"，例如 "22|15"。
    /// 用于歌词当前行高亮（字号、透明度随 IsCurrent 变化）。
    /// </summary>
    public class BoolToDoubleConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool b = value is bool && (bool)value;
            double t = 1.0, f = 0.0;
            var p = parameter as string;
            if (!string.IsNullOrEmpty(p))
            {
                var parts = p.Split('|');
                if (parts.Length == 2)
                {
                    double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out t);
                    double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out f);
                }
            }
            return b ? t : f;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            try
            {
                return System.Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0.0;
            }
            catch
            {
                return false;
            }
        }
    }
}
