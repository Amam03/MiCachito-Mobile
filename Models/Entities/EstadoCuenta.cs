using System.Collections.ObjectModel;

namespace MiCachito.Mobile.Models.Entities;

/// <summary>
/// Reporte Estado de Cuenta (pestaña 1 de Reportes, mockups 9/9.1).
/// FASE 4 (2026-09-22): datos REALES de GET api/mobile/reportes/estado-cuenta.
/// Conceptos y totales llegan calculados por el backend (fórmulas
/// validadas en Fase 1); las filas de sorteos contienen SOLO
/// consignaciones vivas — las ventas solo alimentan Pagarés y
/// al_corriente. Los totales se toman del bloque "totales" del endpoint
/// (el backend es la fuente; la app NO recalcula sumas).
/// </summary>
public class EstadoCuenta
{
    /// <summary>Fecha de emisión del reporte (del endpoint).</summary>
    public DateTime FechaEmision { get; set; } = DateTime.Today;

    /// <summary>Nombre del vendedor (billetero de la sesión, para el PDF).</summary>
    public string Vendedor { get; set; } = string.Empty;

    /// <summary>Plaza/Zona (nombre del CEDIS, para el PDF).</summary>
    public string Plaza { get; set; } = string.Empty;

    /// <summary>
    /// True si ningún documento vencido conserva saldo real. FASE 4: se
    /// recibe del backend pero NO se muestra (decisión Fase 1: sin UI
    /// nueva; el mockup 9.1 no lo pinta).
    /// </summary>
    public bool AlCorriente { get; set; }

    /// <summary>Fondo de Ahorro del bloque de resumen.</summary>
    public decimal FondoDeAhorro { get; set; }

    /// <summary>Fideicomiso del bloque de resumen.</summary>
    public decimal Fideicomiso { get; set; }

    /// <summary>Pagarés del bloque de resumen.</summary>
    public decimal Pagares { get; set; }

    /// <summary>Bolsa Electrónica del bloque de resumen.</summary>
    public decimal BolsaElectronica { get; set; }

    /// <summary>Garantía Total del bloque de resumen.</summary>
    public decimal GarantiaTotal { get; set; }

    /// <summary>Capacidad de Crédito del bloque de resumen.</summary>
    public decimal CapacidadDeCredito { get; set; }

    /// <summary>
    /// Sorteos del estado de cuenta (SOLO consignaciones vivas agrupadas
    /// por sorteo, semántica Fase 1). Vacío = sin documentos.
    /// </summary>
    public ObservableCollection<SorteoEstadoCuenta> Sorteos { get; } = new();

    /// <summary>Total de la columna Vencido (del bloque totales del endpoint).</summary>
    public decimal VencidoTotal { get; set; }

    /// <summary>Total de la columna Consigna (del bloque totales del endpoint).</summary>
    public decimal ConsignaTotal { get; set; }

    /// <summary>Total de la columna Pagos (del bloque totales del endpoint).</summary>
    public decimal PagosTotal { get; set; }

    /// <summary>Total de lo dado sin clasificar por fecha (0 en lo normal).</summary>
    public decimal SinClasificarTotal { get; set; }

    /// <summary>Total final = Vencido + Consigna + Sin clasificar − Pagos (del endpoint, igual que Escritorio).</summary>
    public decimal TotalFinal { get; set; }

    /// <summary>Notas de crédito: importe total original y saldo disponible (sección independiente, como en Escritorio).</summary>
    public ObservableCollection<NotaCreditoEstadoCuenta> Notas { get; } = new();

    /// <summary>Tiempo Aire (crédito TAE): sección independiente; null si el backend no la envía o no aplica.</summary>
    public TiempoAireEstadoCuenta? TiempoAire { get; set; }
}

/// <summary>Resumen del crédito de Tiempo Aire del Estado de Cuenta (mismas cifras que Escritorio).</summary>
public class TiempoAireEstadoCuenta
{
    public decimal Autorizado { get; set; }
    public decimal Consumido { get; set; }
    public decimal Reservado { get; set; }
    public decimal Disponible { get; set; }
    public decimal Abonado { get; set; }
    public decimal Adeudo { get; set; }

    /// <summary>Pagarés TAE vigentes (los cancelados/liquidados no suman al autorizado).</summary>
    public List<PagareTaeEstadoCuenta> Pagares { get; } = new();

    /// <summary>Misma regla que Escritorio: se muestra solo si hay crédito autorizado, adeudo o pagarés vigentes.</summary>
    public bool DebeMostrarse => Autorizado != 0m || Adeudo != 0m || Pagares.Count > 0;
}

public class PagareTaeEstadoCuenta
{
    public string Folio { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public string Vencimiento { get; set; } = "—";
}

/// <summary>Nota de crédito del Estado de Cuenta (importe TOTAL original y disponible).</summary>
public class NotaCreditoEstadoCuenta
{
    public string Folio { get; set; } = string.Empty;
    public string Devolucion { get; set; } = string.Empty;
    public DateTime? Fecha { get; set; }
    public decimal Importe { get; set; }
    public decimal Aplicado { get; set; }
    public decimal Disponible { get; set; }

    /// <summary>Fecha en formato de pantalla ("—" si no hay).</summary>
    public string FechaLarga => Fecha is null ? "—" : Helpers.FormatosFecha.FechaLarga(Fecha.Value);
}

/// <summary>
/// Fila de sorteo del Estado de Cuenta (tarjeta 9.1 y tabla del PDF:
/// Sorteo, Fecha, Cantidad, Vencido, Consigna, Pagos, Total). FASE 4:
/// datos reales del endpoint.
/// </summary>
public class SorteoEstadoCuenta
{
    /// <summary>Etiqueta del sorteo (numero_sorteo, ej. "MAYOR-2025").</summary>
    public string Sorteo { get; set; } = string.Empty;

    /// <summary>Fecha del primer documento de consignación del grupo.</summary>
    public DateTime? Fecha { get; set; }

    /// <summary>Fecha en formato de pantalla "26-octubre-2025" (es-MX fijo); "—" si el sorteo no tiene fecha.</summary>
    public string FechaLarga => Fecha is null ? "—" : Helpers.FormatosFecha.FechaLarga(Fecha.Value);

    /// <summary>Fecha corta del PDF (dd-MM-yyyy); "—" si no hay.</summary>
    public string FechaCorta => Fecha is null ? "—" : Fecha.Value.ToString("dd-MM-yyyy", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Piezas (entero; compatibilidad).</summary>
    public int Cantidad { get; set; }

    /// <summary>Cantidad como la muestra Escritorio: series con 2 decimales en Lotería Nacional; enteros en el resto.</summary>
    public string CantidadTexto { get; set; } = "0";

    /// <summary>Total dado sin clasificar (0 en lo normal).</summary>
    public decimal SinClasificar { get; set; }

    /// <summary>Muestra el renglón «Sin clasificar» solo cuando aplica.</summary>
    public bool TieneSinClasificar => SinClasificar != 0m;
    /// <summary>Importe vencido por fecha (sin descontar pagos).</summary>
    public decimal Vencido { get; set; }

    /// <summary>Importe de consigna.</summary>
    public decimal Consigna { get; set; }

    /// <summary>Importe de pagos aplicados.</summary>
    public decimal Pagos { get; set; }

    /// <summary>Total de la fila (Consigna − Pagos).</summary>
    public decimal Total { get; set; }
}
