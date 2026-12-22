namespace MiCachito.Mobile.Models.Entities;

/// <summary>
/// Billetero del expendio autenticado. Coincide con datosBilletero() del
/// backend mobile (backend-integracion.md §3): perfil + Permisos de Venta
/// (tiene_tiempo_aire / tiene_prod_digitales / tiene_lotenal) + reglas
/// comerciales. Los decimales llegan como string SQL ("12.50") y se
/// conservan tal cual para mostrarlos; parseo numérico solo si se necesita
/// calcular.
/// </summary>
public class BilleteroMobile
{
    public int IdBilletero { get; set; }

    public string? ClaveBilletero { get; set; }

    public string? NombreCompleto { get; set; }

    public string? Estatus { get; set; }

    /// <summary>Permiso de venta Tiempo Aire (Permisos de Venta).</summary>
    public int TieneTiempoAire { get; set; }

    /// <summary>Permiso de venta Sorteos Tec (Permisos de Venta).</summary>
    public int TieneProdDigitales { get; set; }

    /// <summary>Permiso de venta Lotería Nacional (Permisos de Venta).</summary>
    public int TieneLotenal { get; set; }

    // Autorización de Contabilidad CEDIS (Ticket 1-26). null = el backend no la informa (versión anterior): se asume
    // autorizado. 0 = Contabilidad lo deshabilitó: la APP no puede activarlo (el backend también lo rechaza con 422).
    public int? AutorizaTiempoAire { get; set; }

    public int? AutorizaProdDigitales { get; set; }

    public int? AutorizaLotenal { get; set; }

    public string? ComisionTiempoAire { get; set; }

    public string? LimiteVentaDiario { get; set; }

    public string? ComisionPorcentaje { get; set; }

    public string? RetencionIsr { get; set; }

    public string? FondoAhorro { get; set; }

    public string? LimiteCredito { get; set; }
}
