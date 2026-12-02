namespace MiCachito.Mobile.Services;

/// <summary>
/// Validación local del teléfono de una recarga (E6.9). Es solo una ayuda para avisar antes de enviar:
/// las mismas reglas las valida el backend, que es la autoridad (TiempoAireTelefono).
/// </summary>
public static class TiempoAireTelefono
{
    /// <summary>Solo los dígitos del texto.</summary>
    public static string Normalizar(string? texto)
        => new((texto ?? string.Empty).Where(char.IsDigit).ToArray());

    /// <summary>Mensaje de error, o null si el número es aceptable.</summary>
    public static string? Error(string? texto)
    {
        string t = (texto ?? string.Empty).Trim();
        if (t.Length != 10 || !t.All(char.IsAsciiDigit))
        {
            return "El número debe tener 10 dígitos.";
        }

        if (t[0] == '0')
        {
            return "El número no puede empezar con 0.";
        }

        if (t.Distinct().Count() == 1)
        {
            return "Ingresa un número de teléfono real.";
        }

        return null;
    }
}
