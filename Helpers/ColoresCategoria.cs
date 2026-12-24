namespace MiCachito.Mobile.Helpers;

/// <summary>
/// Color de cada categoría del reporte de Facturación (pie, leyenda y PDF). Es presentación, nunca dato contable.
/// Reglas: (1) las categorías con color definido lo conservan (Mayor, Superior, Zodiaco, Especial); (2) las demás conocidas
/// (Gordito Navideño, Prorrápidos, Magno...) tienen color fijo propio; (3) cualquier categoría nueva recibe un color de la
/// paleta de forma DETERMINISTA (hash estable del nombre, sin aleatoriedad) y sin repetir un color ya usado en el mismo reporte.
/// </summary>
public static class ColoresCategoria
{
    /// <summary>Gris para «N/A» (categoría ausente).</summary>
    public const string Gris = "#9E9E9E";

    private static readonly Dictionary<string, string> Fijos = new(StringComparer.OrdinalIgnoreCase)
    {
        // Mockup 9.3 (se conservan tal cual).
        ["Mayor"] = "#FFB600",
        ["Superior"] = "#4D9D2E",
        ["Zodiaco"] = "#ED40A9",
        ["Especial"] = "#0278D7",
        // Categorías que antes salían todas en gris.
        ["Gordito Navideño"] = "#D84315",
        ["Prorrápidos de 20"] = "#00ACC1",
        ["Prorrápidos de 50"] = "#7E57C2",
        ["Magno"] = "#8D6E63",
        ["Tradicional"] = "#5C6BC0",
        ["Tiempo Aire"] = "#0E8FE8",
        ["N/A"] = Gris,
    };

    /// <summary>Paleta de respaldo para categorías nuevas (distinta de los colores fijos y entre sí).</summary>
    private static readonly string[] Paleta =
    {
        "#00897B", "#C0CA33", "#F4511E", "#3949AB", "#8E24AA", "#039BE5",
        "#7CB342", "#FDD835", "#6D4C41", "#546E7A", "#E91E63", "#26C6DA",
    };

    /// <summary>
    /// Asigna un color a cada categoría del reporte: el mismo conjunto de categorías siempre produce los mismos colores
    /// y dos categorías del reporte nunca comparten color mientras haya colores disponibles.
    /// </summary>
    public static Dictionary<string, string> Asignar(IEnumerable<string> categorias)
    {
        var resultado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> nombres = categorias.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        foreach (string n in nombres)
        {
            if (Fijos.TryGetValue(n, out string? fijo))
            {
                resultado[n] = fijo;
                usados.Add(fijo);
            }
        }

        // Orden estable (alfabético ordinal) para que la asignación no dependa del orden de llegada.
        foreach (string n in nombres.Where(x => !resultado.ContainsKey(x)).OrderBy(x => x, StringComparer.Ordinal))
        {
            int inicio = (int)(HashEstable(n) % (uint)Paleta.Length);
            string elegido = Paleta[inicio];
            for (int i = 0; i < Paleta.Length; i++)
            {
                string candidato = Paleta[(inicio + i) % Paleta.Length];
                if (!usados.Contains(candidato))
                {
                    elegido = candidato;
                    break;
                }
            }

            resultado[n] = elegido;
            usados.Add(elegido);
        }

        return resultado;
    }

    /// <summary>FNV-1a de 32 bits (string.GetHashCode es aleatorio entre ejecuciones en .NET: no sirve aquí).</summary>
    private static uint HashEstable(string texto)
    {
        uint h = 2166136261;
        foreach (char c in texto.ToUpperInvariant())
        {
            h = (h ^ c) * 16777619;
        }

        return h;
    }
}
