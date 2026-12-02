using Microsoft.Maui.Graphics;

namespace MiCachito.Mobile.Models.Entities;

/// <summary>
/// DTO de un proveedor de tiempo aire para la pantalla de selección.
/// Fecha: 2026-08-14. Persona: UI-only — sin conexión a backend todavía.
/// </summary>
public class ProveedorTiempoAire
{
    public int Id { get; set; }

    /// <summary>
    /// Nombre del proveedor (ej. Telcel, AT&amp;T, Movistar, Bait).
    /// </summary>
    public string NombreProveedor { get; set; } = string.Empty;

    /// <summary>
    /// Sub-producto del proveedor (ej. "Recarga", "Paquete", "Internet").
    /// Puede ser null cuando el proveedor no tiene sub-productos.
    /// </summary>
    public string? Subproducto { get; set; }

    /// <summary>
    /// Texto a mostrar en la tarjeta.
    /// Si hay subproducto, muestra "NombreProveedor Subproducto"
    /// (ej. "Telcel RECARGA", "Bait Internet en Casa", "VALOR TELECOM CASA").
    /// Si no hay subproducto, muestra solo NombreProveedor (ej. "AT&amp;T", "Movistar").
    /// </summary>
    public string DisplayText =>
        string.IsNullOrWhiteSpace(Subproducto)
            ? NombreProveedor
            : $"{NombreProveedor} {Subproducto}";

    /// <summary>True si el proveedor tiene sub-producto (Recarga, Paquete, Internet…).</summary>
    public bool TieneSubproducto => !string.IsNullOrWhiteSpace(Subproducto);

    /// <summary>
    /// Servicio a mostrar bajo el logo de la tarjeta: el sub-producto tal como lo entrega el
    /// catálogo, solo con formato de presentación ("RECARGA" → "Recarga", "X TIEMPO" → "X Tiempo").
    /// No inventa servicios: vacío cuando el catálogo no trae sub-producto.
    /// </summary>
    public string ServicioTexto =>
        string.IsNullOrWhiteSpace(Subproducto)
            ? string.Empty
            : System.Globalization.CultureInfo.GetCultureInfo("es-MX").TextInfo
                .ToTitleCase(Subproducto.Trim().ToLowerInvariant());

    /// <summary>
    /// Color de fondo de la tarjeta (color de marca del proveedor).
    /// </summary>
    public Color ColorTarjeta { get; set; } = Color.FromArgb("#002F7A");

    /// <summary>
    /// Nombre del recurso de imagen del logo (sin extensión).
    /// </summary>
    public string LogoIcon { get; set; } = "logo_telcel";

    /// <summary>
    /// Color del texto sobre la tarjeta.
    /// </summary>
    public Color TextColor { get; set; } = Colors.White;

    /// <summary>
    /// Ancho del logo en la tarjeta.
    /// </summary>
    public double LogoWidth { get; set; } = 80;

    /// <summary>
    /// Alto del logo en la tarjeta.
    /// </summary>
    public double LogoHeight { get; set; } = 32;

    /// <summary>
    /// Código del proveedor en el backend (E6.9): es el valor que se envía como
    /// <c>codigo_proveedor</c> al solicitar una recarga. Null mientras el proveedor
    /// provenga solo de los datos locales (Data/TiempoAireData, solo apariencia).
    /// </summary>
    public string? CodigoProveedor { get; set; }

    /// <summary>
    /// Lista de montos disponibles para este proveedor/subproducto.
    /// E6.9: los montos válidos vienen del backend (TiempoAireService); la lista local de
    /// Data/TiempoAireData ya no se usa para vender, solo conserva colores y logos.
    /// </summary>
    public IReadOnlyList<decimal> Montos { get; set; } = Array.Empty<decimal>();
}