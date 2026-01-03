using System.Globalization;
using System.Windows.Data;

namespace SelfBI.App.Converters
{
    public class RadioIntConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null || parameter == null)
            {
                return false;
            }

            int integer = (int)value;
            int param = int.Parse(parameter.ToString());

            return integer == param;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (bool)value ? int.Parse(parameter.ToString()) : Binding.DoNothing;
        }
    }
}
