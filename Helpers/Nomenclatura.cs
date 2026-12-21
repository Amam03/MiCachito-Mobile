using System.Text.RegularExpressions;

namespace MiCachito.Mobile.Helpers;

/// <summary>
/// Nomenclatura visible: el nombre guardado "CEDIS Puebla" se muestra como "Almacén Puebla".
/// Solo presentación: los datos, claves JSON e identificadores no cambian.
/// </summary>
public static class Nomenclatura
{
    // Palabra suelta "CEDIS", absorbiendo un "Almacén" previo para no repetirlo
    private static readonly Regex Cedis = new(
        @"(?<![\w.@-])(?:almac[eé]n\s+(?:del?\s+)?)?cedis(?![\w@-]|\.\w)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Presentar(string? texto) =>
        string.IsNullOrEmpty(texto) ? string.Empty : Cedis.Replace(texto, "Almacén");
}
