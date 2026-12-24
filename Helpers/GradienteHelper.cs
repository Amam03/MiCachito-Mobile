using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MiCachito.Mobile.Helpers;

/// <summary>
/// Crea el degradado (mismo tono, de más claro a más oscuro) que usan las tarjetas y encabezados
/// del rediseño visual. Solo apariencia: no toca datos ni reglas de negocio.
/// </summary>
public static class GradienteHelper
{
    /// <summary>Degradado diagonal del color base hacia una variante más oscura del mismo tono.</summary>
    public static LinearGradientBrush Crear(Color baseColor)
    {
        baseColor.ToHsl(out var h, out var s, out var l);

        // Inicio: el color de marca, sin pasar de un brillo medio para que el texto blanco se lea.
        var inicio = Color.FromHsla(h, s, Math.Min(l, 0.50f), 1f);
        // Fin: mismo tono ligeramente desplazado y bastante más oscuro.
        var hFin = (h + 0.97f) % 1f;
        var oscuro = Color.FromHsla(hFin, s, Math.Max(0.14f, Math.Min(l, 0.50f) * 0.52f), 1f);
        // Se mezcla con el azul noche de la app para que todos los degradados armonicen con el fondo.
        const float mezcla = 0.38f;
        var fin = new Color(
            oscuro.Red + (0x06 / 255f - oscuro.Red) * mezcla,
            oscuro.Green + (0x06 / 255f - oscuro.Green) * mezcla,
            oscuro.Blue + (0x51 / 255f - oscuro.Blue) * mezcla,
            1f);

        return new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(inicio, 0f),
                new GradientStop(fin, 1f),
            },
            new Point(0, 0),
            new Point(1, 1));
    }

    /// <summary>Igual que <see cref="Crear(Color)"/> a partir de un color hexadecimal (#RRGGBB).</summary>
    public static LinearGradientBrush Crear(string? hex)
    {
        Color color;
        try
        {
            color = string.IsNullOrWhiteSpace(hex) ? Color.FromArgb("#4125F4") : Color.FromArgb(hex);
        }
        catch (Exception)
        {
            color = Color.FromArgb("#4125F4");
        }

        return Crear(color);
    }
}
