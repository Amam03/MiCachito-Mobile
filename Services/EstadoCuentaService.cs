using MiCachito.Mobile.Api;
using MiCachito.Mobile.Helpers;
using MiCachito.Mobile.Models.Entities;

namespace MiCachito.Mobile.Services;

/// <summary>
/// Fuente del reporte Estado de Cuenta (pestaña 1 de Reportes, mockup
/// 9.1) contra la API real: GET api/mobile/reportes/estado-cuenta (sin
/// parámetros — el backend toma SIEMPRE el billetero de la sesión).
///
/// FASE 4 (2026-09-22): reemplaza la estructura en cero de fase interfaz.
/// El endpoint entrega conceptos y totales YA calculados (fórmulas
/// validadas en Fase 1) y una fila por sorteo con SOLO consignaciones
/// vivas; las filas sin fecha se descartan (no se inventan). Lanza
/// ApiException en errores HTTP; la red caída llega como
/// HttpRequestException/TaskCanceled — el VM la captura y muestra el
/// aviso sin inventar datos.
/// </summary>
public class EstadoCuentaService
{
    private const string Ruta = "api/mobile/reportes/estado-cuenta";

    private readonly IApiClient _api;

    public EstadoCuentaService(IApiClient api)
    {
        _api = api;
    }

    /// <summary>
    /// Consulta el estado de cuenta del billetero de la sesión y lo
    /// mapea a la entidad de dominio (resumen + filas + totales).
    /// </summary>
    public async Task<EstadoCuenta?> ObtenerAsync(CancellationToken cancellationToken = default)
    {
        EstadoCuentaApi? api = await _api.GetAsync<EstadoCuentaApi>(Ruta, cancellationToken)
            .ConfigureAwait(false);
        if (api is null)
        {
            return null;
        }

        var estado = new EstadoCuenta
        {
            Vendedor = api.Billetero?.Nombre ?? string.Empty,
            Plaza = MiCachito.Mobile.Helpers.Nomenclatura.Presentar(api.Billetero?.Cedis),
            AlCorriente = api.AlCorriente,
            FondoDeAhorro = api.Conceptos?.FondoDeAhorro ?? 0m,
            Fideicomiso = api.Conceptos?.Fideicomiso ?? 0m,
            Pagares = api.Conceptos?.Pagares ?? 0m,
            BolsaElectronica = api.Conceptos?.BolsaElectronica ?? 0m,
            GarantiaTotal = api.Conceptos?.GarantiaTotal ?? 0m,
            CapacidadDeCredito = api.Conceptos?.CapacidadDeCredito ?? 0m,
            VencidoTotal = api.Totales?.Vencido ?? 0m,
            ConsignaTotal = api.Totales?.Consigna ?? 0m,
            SinClasificarTotal = api.Totales?.SinClasificar ?? 0m,
            PagosTotal = api.Totales?.Pagos ?? 0m,
            TotalFinal = api.Totales?.Total ?? 0m,
        };

        // Fecha de emisión cruda del backend → fecha segura es-MX.
        if (FormatosFecha.TryParseFechaBackend(api.FechaEmision, out DateOnly emision))
        {
            estado.FechaEmision = emision.ToDateTime(TimeOnly.MinValue);
        }

        foreach (SorteoEstadoCuentaApi s in api.Sorteos ?? new List<SorteoEstadoCuentaApi>())
        {
            // Fecha cruda del backend → DateOnly es-MX seguro (patrón FA/FAC). Un sorteo SIN fecha (p. ej. sin clasificar) se
            // muestra igual, con "—": es el mismo reporte de Escritorio, no se descartan filas ni se inventa la fecha.
            DateTime? fechaFila = FormatosFecha.TryParseFechaBackend(s.Fecha, out DateOnly fecha)
                ? fecha.ToDateTime(TimeOnly.MinValue)
                : null;

            estado.Sorteos.Add(new SorteoEstadoCuenta
            {
                Sorteo = s.Sorteo,
                Fecha = fechaFila,
                Cantidad = s.Cantidad,
                CantidadTexto = FormatearCantidad(s),
                SinClasificar = s.SinClasificar,
                Vencido = s.Vencido,
                Consigna = s.Consigna,
                Pagos = s.Pagos,
                Total = s.Total,
            });
        }

        foreach (NotaCreditoEstadoCuentaApi n in api.NotasCredito ?? new List<NotaCreditoEstadoCuentaApi>())
        {
            estado.Notas.Add(new NotaCreditoEstadoCuenta
            {
                Folio = n.FolioNota,
                Devolucion = n.FolioDevolucion ?? string.Empty,
                Fecha = FormatosFecha.TryParseFechaBackend(n.Fecha, out DateOnly fn) ? fn.ToDateTime(TimeOnly.MinValue) : null,
                Importe = n.Importe,
                Aplicado = n.Aplicado,
                Disponible = n.Disponible,
            });
        }

        if (api.TiempoAire is { Configurado: true } ta)
        {
            var tiempoAire = new TiempoAireEstadoCuenta
            {
                Autorizado = ta.Autorizado,
                Consumido = ta.Consumido,
                Reservado = ta.Reservado,
                Disponible = ta.Disponible,
                Abonado = ta.Abonado,
                Adeudo = ta.Adeudo,
            };
            foreach (PagareTaeEstadoCuentaApi p in (ta.Pagares ?? new List<PagareTaeEstadoCuentaApi>())
                         .Where(p => string.Equals(p.Estatus, "vigente", StringComparison.OrdinalIgnoreCase)))
            {
                tiempoAire.Pagares.Add(new PagareTaeEstadoCuenta
                {
                    Folio = p.Folio,
                    Importe = p.Importe,
                    Vencimiento = FormatosFecha.TryParseFechaBackend(p.FechaVencimiento, out DateOnly venc)
                        ? venc.ToString("dd-MM-yyyy", System.Globalization.CultureInfo.CurrentCulture)
                        : "—",
                });
            }

            estado.TiempoAire = tiempoAire.DebeMostrarse ? tiempoAire : null;
        }

        return estado;
    }

    /// <summary>
    /// Cantidad como en Escritorio: Lotería Nacional en series con 2 decimales (0.20, 3.00); el resto en enteros. Con un
    /// backend anterior (sin cantidad_valor) se muestra el entero que mande.
    /// </summary>
    public static string FormatearCantidad(SorteoEstadoCuentaApi s)
    {
        if (s.CantidadValor is not decimal valor)
        {
            return s.Cantidad.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return string.Equals(s.Unidad, "series", StringComparison.OrdinalIgnoreCase)
            ? valor.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
            : decimal.Round(valor, 0, MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    }
}
