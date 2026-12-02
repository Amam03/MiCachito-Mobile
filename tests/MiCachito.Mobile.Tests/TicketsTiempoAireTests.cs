using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Entities;
using MiCachito.Mobile.Models.Responses;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Tickets de venta de Tiempo Aire: mapeo del historial/detalle (JSON con la forma real que devuelve
/// VentasController: ventas_electronicas) a <see cref="MovimientoVenta"/> y rutas de detalle.
/// </summary>
public class TicketsTiempoAireTests
{
    private static readonly JsonSerializerOptions Opciones = new() { PropertyNameCaseInsensitive = true };

    // Fila real de GET api/mobile/ventas (operacion 2610 de la BD de pruebas).
    private const string FilaHistorial =
        """{"id_venta":2610,"folio":"2610","tipo":"tiempo_aire","estatus":"activa","fecha_venta":"2026-12-02 13:44:47","total":100,"id_sorteo":null,"descripcion":"Tiempo Aire Electrónico","cliente":null,"compania":"Movistar","telefono":"5555555560"}""";

    // Respuesta real de GET api/mobile/ventas/electronicas/2610.
    private const string Detalle =
        """{"id_venta":2610,"folio":"2610","tipo":"tiempo_aire","estatus":"activa","fecha_venta":"2026-12-02 13:44:47","subtotal":100,"total":100,"vendedor":"ALBERTO BONILLA RAMIREZ","cedis":"CEDIS Puebla","cliente":null,"partidas":[],"compania":"Movistar","telefono":"5555555560","monto":100,"folio_transaccion":"TAECEL-PRB-261200088502"}""";

    [Fact]
    public void Historial_MapeaLaRecargaComoTiempoAire()
    {
        var api = JsonSerializer.Deserialize<VentaHistorialApi>(FilaHistorial, Opciones)!;
        MovimientoVenta m = MovimientoVenta.DesdeHistorial(api);

        Assert.Equal(TipoVenta.TiempoAire, m.Tipo);
        Assert.Equal(2610, m.IdVenta);
        Assert.Equal("2610", m.Folio);
        Assert.Equal(100m, m.Importe);
        Assert.Equal("Tiempo Aire Electrónico", m.Descripcion);
        Assert.Equal("Movistar", m.Compania);
        Assert.Equal("5555555560", m.Telefono);
        Assert.Equal("$100.00", m.MontoPaquete);
        Assert.Null(m.Sorteo);
        Assert.Equal("PÚBLICO EN GENERAL", m.Cliente);
        Assert.Equal(new DateOnly(2026, 12, 2), m.Fecha);
        Assert.Equal("ticket-ta-2610", m.NombreArchivoPdf);
    }

    [Fact]
    public void Historial_UnaVentaLotenalNoSeAfectaPorLosCamposNuevos()
    {
        const string json = """{"id_venta":96,"folio":"V-20260805-73778","tipo":"lotenal","estatus":"devuelta","fecha_venta":"2026-08-05 20:06:54","total":200,"id_sorteo":7,"descripcion":"MAYOR - 4024","cliente":null}""";
        var api = JsonSerializer.Deserialize<VentaHistorialApi>(json, Opciones)!;
        MovimientoVenta m = MovimientoVenta.DesdeHistorial(api);

        Assert.Equal(TipoVenta.Lotenal, m.Tipo);
        Assert.Equal("MAYOR - 4024", m.Sorteo);
        Assert.Null(m.Compania);
        Assert.Null(m.Telefono);
        Assert.Null(m.MontoPaquete);
    }

    [Fact]
    public void Detalle_MapeaLosDatosDelTicketDeTiempoAire()
    {
        var api = JsonSerializer.Deserialize<VentaDetalleApi>(Detalle, Opciones)!;
        MovimientoVenta m = MovimientoVenta.DesdeDetalle(api);

        Assert.Equal(TipoVenta.TiempoAire, m.Tipo);
        Assert.Equal("Movistar", m.Compania);
        Assert.Equal("5555555560", m.Telefono);
        Assert.Equal("$100.00", m.MontoPaquete);
        Assert.Equal("TAECEL-PRB-261200088502", m.FolioTransaccion);
        Assert.Equal("CEDIS Puebla", m.Cedis);
        Assert.Equal("ALBERTO BONILLA RAMIREZ", m.Vendedor);
        Assert.Equal("Tiempo Aire Electrónico", m.Descripcion);
        Assert.Equal(new DateTime(2026, 12, 2, 13, 44, 47), m.FechaHoraMovimiento);
        Assert.Empty(m.Partidas!);
    }

    [Fact]
    public void Endpoints_TiempoAireUsaSuPropiaRutaDeDetalle()
    {
        Assert.Equal("api/mobile/ventas/electronicas/2610",
            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                ApiEndpoints.MobileVentasHistorial.DetalleElectronica, 2610));
        Assert.Equal("api/mobile/ventas/96",
            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                ApiEndpoints.MobileVentasHistorial.Detalle, 96));
    }
}
