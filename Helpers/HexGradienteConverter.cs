using System.Globalization;

namespace MiCachito.Mobile.Helpers;

/// <summary>Convierte un color hexadecimal (ColorHex del sorteo) en un degradado de la misma tonalidad.</summary>
public sealed class HexGradienteConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => GradienteHelper.Crear(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
