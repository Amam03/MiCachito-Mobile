namespace MiCachito.Mobile.Services.Scanning;

/// <summary>
/// Ticket 14-23: cachitos que cubre una presentación de Lotería Nacional al devolver, con la MISMA regla que Desktop
/// (front/src/utils/vigesimo_reconstructor.py) y que el backend (VentasController::expandirItemsPorPresentacion):
/// <list type="bullet">
/// <item>Cachito (1): solo el vigésimo escaneado.</item>
/// <item>Tira (5): el escaneado es el PRIMERO → f..f+4 (sin pasar de 20).</item>
/// <item>Serie (20): el escaneado es el ÚLTIMO → (f-19)..f, es decir, hay que escanear el vigésimo 20.</item>
/// </list>
/// </summary>
public static class PresentacionDevolucion
{
    public const int Cachito = 1;
    public const int Tira = 5;
    public const int Serie = 20;

    /// <summary>
    /// Rango de vigésimos (inicio, fin) que cubre la presentación, o un mensaje de error si el vigésimo escaneado no
    /// permite armarla.
    /// </summary>
    public static (int Inicio, int Fin, string? Error) Rango(int? vigesimo, int cantidad)
    {
        if (cantidad is not (Cachito or Tira or Serie))
        {
            return (0, 0, $"Cantidad {cantidad} no válida (cachito 1, tira 5 o serie 20).");
        }

        if (vigesimo is not int f || f < 1 || f > 20)
        {
            return cantidad == Cachito
                ? (0, 0, null)
                : (0, 0, "No se pudo leer el vigésimo del boleto para armar la tira o la serie.");
        }

        return cantidad switch
        {
            Serie when f - 19 < 1 =>
                (0, 0, $"Para devolver la serie completa escanea el cachito 20 (escaneaste el {f})."),
            Serie => (f - 19, f, null),
            Tira when f + 4 > 20 =>
                (0, 0, $"La tira inicia en el cachito escaneado ({f}) y no completa 5 cachitos."),
            Tira => (f, f + 4, null),
            _ => (f, f, null),
        };
    }

    /// <summary>True si los rangos [a1,b1] y [a2,b2] comparten algún vigésimo.</summary>
    public static bool SeEnciman(int a1, int b1, int a2, int b2) => a1 <= b2 && a2 <= b1;
}
