using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using BedrockClient.Core.Theming;

namespace BedrockClient.UI.Converters;

/// <summary>Wandelt eine Farbangabe wie <c>#3DDC84</c> in einen Brush um (z. B. für Farbvorschauen).</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && HexColor.TryNormalize(hex, out var normalized))
        {
            var (r, g, b) = HexColor.ToRgb(normalized);
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        return Brushes.Transparent;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
