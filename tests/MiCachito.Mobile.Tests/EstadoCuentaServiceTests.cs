using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Entities;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Estado de Cuenta de Mobile = el mismo reporte de Escritorio: la app NO recalcula; solo mapea lo que manda el backend
/// (EstadoCuentaBilleteroService) y lo presenta. Verifica el mapeo de importes, cantidades, fechas y notas de crédito.
/// </summary>
public class EstadoCuentaServiceTests
{
    private const string Json = """
    {
      "billetero": { "nombre": "ALBERTO", "cedis": "Zona Centro" },
      "fecha_emision": "2026-12-01",
      "al_corriente": false,
      "conceptos": { "fondo_ahorro": 13915, "fideicomiso": 0, "pagares": 0, "bolsa_electronica": 0, "garantia_total": 13915, "capacidad_credito": 13544.78 },
      "sorteos": [
        { "sorteo": "SUPERIOR 2902", "fecha": "2026-10-30", "cantidad": 60, "cantidad_valor": 3, "unidad": "series",
          "vencido": 2121.36, "consigna": 0, "sin_clasificar": 0, "pagos": 1914.24, "total": 207.12 },
        { "sorteo": "MAYOR 4036", "fecha": "2026-11-17", "cantidad": 4, "cantidad_valor": 0.2, "unidad": "series",
          "vencido": 106.08, "consigna": 0, "sin_clasificar": 0, "pagos": 29.56, "total": 76.52 },
        { "sorteo": "PRORRÁPIDOS DE 50", "fecha": null, "cantidad": 3, "cantidad_valor": 3, "unidad": "piezas",
          "vencido": 0, "consigna": 0, "sin_clasificar": 150, "pagos": 0, "total": 150 }
      ],
      "totales": { "vencido": 2227.44, "consigna": 0, "sin_clasificar": 150, "pagos": 1943.8, "total": 433.64 },
      "notas_credito": [
        { "folio_nota": "NC-MA-1", "folio_devolucion": "MA-1", "fecha": "2026-12-01", "importe": 707.12, "aplicado": 100, "disponible": 607.12 }
      ],
      "total_notas_credito": 707.12, "total_notas_disponible": 607.12
    }
    """;

    private sealed class ApiFalsa : IApiClient
    {
        private readonly string _json;
        public ApiFalsa(string json) => _json = json;
        public Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken = default) =>
            Task.FromResult(JsonSerializer.Deserialize<T>(_json));
        public Task<T?> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> PostAsync<T>(string path, object? body, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> PutAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task MapeaLosMismosImportesQueEscritorioSinRecalcular()
    {
        EstadoCuenta? e = await new EstadoCuentaService(new ApiFalsa(Json)).ObtenerAsync();
        Assert.NotNull(e);
        Assert.Equal(3, e!.Sorteos.Count);
        Assert.Equal((2121.36m, 0m, 1914.24m, 207.12m), (e.Sorteos[0].Vencido, e.Sorteos[0].Consigna, e.Sorteos[0].Pagos, e.Sorteos[0].Total));
        Assert.Equal((2227.44m, 0m, 1943.8m, 433.64m), (e.VencidoTotal, e.ConsignaTotal, e.PagosTotal, e.TotalFinal));
        Assert.Equal(150m, e.SinClasificarTotal);
        Assert.Equal(13915m, e.GarantiaTotal);
        Assert.Equal(13544.78m, e.CapacidadDeCredito);
        Assert.Equal("Zona Centro", e.Plaza);
    }

    [Fact]
    public async Task LaCantidadSeMuestraComoEnEscritorio()
    {
        EstadoCuenta e = (await new EstadoCuentaService(new ApiFalsa(Json)).ObtenerAsync())!;
        Assert.Equal("3.00", e.Sorteos[0].CantidadTexto);   // series con 2 decimales
        Assert.Equal("0.20", e.Sorteos[1].CantidadTexto);
        Assert.Equal("3", e.Sorteos[2].CantidadTexto);      // piezas enteras
    }

    [Fact]
    public async Task UnSorteoSinFechaNoSeDescartaNiSeInventaLaFecha()
    {
        EstadoCuenta e = (await new EstadoCuentaService(new ApiFalsa(Json)).ObtenerAsync())!;
        SorteoEstadoCuenta s = e.Sorteos[2];
        Assert.Null(s.Fecha);
        Assert.Equal("—", s.FechaCorta);
        Assert.Equal("—", s.FechaLarga);
        Assert.True(s.TieneSinClasificar);
        Assert.Equal(150m, s.SinClasificar);
        Assert.False(e.Sorteos[0].TieneSinClasificar);
    }

    [Fact]
    public async Task LasNotasMuestranImporteTotalYDisponible()
    {
        EstadoCuenta e = (await new EstadoCuentaService(new ApiFalsa(Json)).ObtenerAsync())!;
        NotaCreditoEstadoCuenta n = Assert.Single(e.Notas);
        Assert.Equal("NC-MA-1", n.Folio);
        Assert.Equal("MA-1", n.Devolucion);
        Assert.Equal(707.12m, n.Importe);     // importe total original (no baja con el uso)
        Assert.Equal(100m, n.Aplicado);
        Assert.Equal(607.12m, n.Disponible);
    }

    [Fact]
    public void ConUnBackendAnteriorSeMuestraElEnteroQueMande()
    {
        var s = new SorteoEstadoCuentaApi { Cantidad = 26 };   // sin cantidad_valor
        Assert.Equal("26", EstadoCuentaService.FormatearCantidad(s));
    }
}
