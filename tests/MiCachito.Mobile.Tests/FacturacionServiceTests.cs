using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Helpers;
using MiCachito.Mobile.Models.Entities;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Facturación de Mobile: la app NO recalcula reglas de negocio (el backend entrega los mismos importes que Escritorio);
/// solo mapea y presenta. Verifica la etiqueta por dotación, los colores por categoría y que la gráfica de pastel nunca
/// reciba valores negativos sin alterar los importes reales de la leyenda.
/// </summary>
public class FacturacionServiceTests
{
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

    private static string Json(params (string fecha, string sorteo, string cat, decimal ent, decimal dev, decimal venta, decimal gan)[] filas)
    {
        string regs = string.Join(",", filas.Select(f =>
            $"{{\"fecha\":\"{f.fecha}\",\"sorteo\":\"{f.sorteo}\",\"dotacion\":null,\"categoria\":\"{f.cat}\",\"entrega\":{f.ent},\"devolucion\":{f.dev}," +
            $"\"venta\":{f.venta},\"factura\":0,\"ganancia\":{f.gan},\"comision\":{f.gan},\"comision_pct\":12,\"cantidad_entrega\":1,\"cantidad_devolucion\":0,\"cantidad_venta\":1}}"));
        return $"{{\"vendedor\":\"X\",\"comision_pct\":12,\"registros\":[{regs}]}}";
    }

    private static Task<Facturacion?> Obtener(string json) =>
        new FacturacionService(new ApiFalsa(json)).ObtenerAsync(new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));

    [Fact]
    public async Task LaEtiquetaDelSorteoConservaNombreYDotacion()
    {
        Facturacion r = (await Obtener(Json(("2026-12-01", "GORDITO NAVIDEÑO 225", "Gordito Navideño", 4800, 2400, 4800, 288))))!;
        Assert.Equal("GORDITO NAVIDEÑO 225", Assert.Single(r.Registros).Sorteo);
    }

    [Fact]
    public void LosColoresDefinidosSeConservan()
    {
        Dictionary<string, string> c = ColoresCategoria.Asignar(new[] { "Mayor", "Superior", "Zodiaco", "Especial" });
        Assert.Equal("#FFB600", c["Mayor"]);
        Assert.Equal("#4D9D2E", c["Superior"]);
        Assert.Equal("#ED40A9", c["Zodiaco"]);
        Assert.Equal("#0278D7", c["Especial"]);
    }

    [Fact]
    public void TodasLasCategoriasConocidasTienenColorDistinto()
    {
        string[] cats = { "Mayor", "Superior", "Zodiaco", "Especial", "Gordito Navideño", "Prorrápidos de 20", "Prorrápidos de 50", "Magno", "Tradicional" };
        Dictionary<string, string> c = ColoresCategoria.Asignar(cats);
        Assert.Equal(cats.Length, c.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(ColoresCategoria.Gris, cats.Select(x => c[x]));
    }

    [Fact]
    public void CategoriasNuevasRecibenColorDeterministaYSinRepetir()
    {
        string[] cats = { "Mayor", "Lotería Nueva A", "Lotería Nueva B", "Lotería Nueva C" };
        Dictionary<string, string> a = ColoresCategoria.Asignar(cats);
        Dictionary<string, string> b = ColoresCategoria.Asignar(cats.Reverse());   // otro orden de llegada
        Assert.Equal(a.OrderBy(x => x.Key).ToList(), b.OrderBy(x => x.Key).ToList());   // mismo resultado siempre
        Assert.Equal(cats.Length, a.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());   // sin repetir
    }

    [Fact]
    public async Task LaGraficaYLaLeyendaUsanElMismoColor()
    {
        Facturacion r = (await Obtener(Json(("2026-12-01", "MAYOR 4036", "Mayor", 150, 30, 150, 14.4m),
            ("2026-12-01", "GORDITO NAVIDEÑO 225", "Gordito Navideño", 100, 0, 100, 12))))!;
        Dictionary<string, string> esperado = ColoresCategoria.Asignar(new[] { "Mayor", "Gordito Navideño" });
        Assert.All(r.Categorias, c => Assert.Equal(esperado[c.Nombre], c.ColorHex));
    }

    [Fact]
    public async Task UnaCategoriaConMontoNegativoNoEnviaValoresNegativosAlPastelNiAlteraSusImportes()
    {
        // Venta negativa (caso hipotético de un backend con neto): el pastel solo usa montos positivos; el importe real se conserva.
        Facturacion r = (await Obtener(Json(("2026-12-01", "SUPERIOR 2902", "Superior", 800, 840, -40, -4.8m),
            ("2026-12-01", "MAYOR 4036", "Mayor", 150, 30, 120, 14.4m))))!;
        CategoriaFacturacion sup = r.Categorias.Single(c => c.Nombre == "Superior");
        CategoriaFacturacion may = r.Categorias.Single(c => c.Nombre == "Mayor");
        Assert.Equal(-40m, sup.Monto);          // el importe real no se altera
        Assert.Equal(0.0, sup.Porcentaje);      // sin rebanada
        Assert.Equal(100.0, may.Porcentaje, 6); // el positivo ocupa el pastel
        Assert.All(r.Categorias, c => Assert.True(c.Porcentaje >= 0.0));
        Assert.Equal(80m, r.TotalFacturado);    // el total real sigue siendo la suma de los importes
    }

    [Fact]
    public async Task ConNetoNegativoElPastelNoTieneRebanadasPeroLosImportesSiguenReales()
    {
        Facturacion r = (await Obtener(Json(("2026-12-01", "SUPERIOR 2902", "Superior", 0, 840, -840, -100),
            ("2026-12-01", "GORDITO NAVIDEÑO 225", "Gordito Navideño", 0, 600, -600, -72))))!;
        Assert.All(r.Categorias, c => Assert.Equal(0.0, c.Porcentaje));
        Assert.Equal(-1440m, r.TotalFacturado);
        Assert.Equal(new[] { -840m, -600m }, r.Categorias.Select(c => c.Monto).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void PorcentajeDeGraficaNuncaEsNegativoNiDivideEntreCero()
    {
        Assert.Equal(0.0, FacturacionService.PorcentajeDeGrafica(-5m, 100m));
        Assert.Equal(0.0, FacturacionService.PorcentajeDeGrafica(5m, 0m));
        Assert.Equal(25.0, FacturacionService.PorcentajeDeGrafica(25m, 100m));
    }

    private static string JsonConPct(params (string cat, decimal pct, decimal venta)[] filas)
    {
        string regs = string.Join(",", filas.Select(f =>
            $"{{\"fecha\":\"2026-12-01\",\"sorteo\":\"X\",\"categoria\":\"{f.cat}\",\"entrega\":{f.venta},\"devolucion\":0,\"venta\":{f.venta},\"ganancia\":1,\"comision_pct\":{f.pct}}}"));
        return $"{{\"vendedor\":\"X\",\"comision_pct\":0,\"registros\":[{regs}]}}";
    }

    [Fact]
    public async Task LaComisionDeCadaCategoriaSaleDelPorcentajeQueEntregaElBackendNoDeUnValorFijo()
    {
        // Si Contabilidad CEDIS cambia el porcentaje, el backend lo envía distinto y el reporte lo refleja tal cual.
        Facturacion a = (await Obtener(JsonConPct(("Mayor", 12m, 100), ("Superior", 15m, 100), ("Prorrápidos de 20", 0m, 20))))!;
        Assert.Equal("12%", a.ComisionDeCategoria("Mayor"));
        Assert.Equal("15%", a.ComisionDeCategoria("Superior"));
        Assert.Equal("0%", a.ComisionDeCategoria("Prorrápidos de 20"));
        Facturacion b = (await Obtener(JsonConPct(("Mayor", 18.5m, 100))))!;
        Assert.Equal("18.5%", b.ComisionDeCategoria("Mayor"));
    }

    [Fact]
    public async Task UnaCategoriaConPorcentajesDistintosIndicaSegunProductoYSinVentaNoMuestraNada()
    {
        Facturacion r = (await Obtener(JsonConPct(("Universitarios", 10m, 100), ("Universitarios", 12m, 50))))!;
        Assert.Equal("según producto", r.ComisionDeCategoria("Universitarios"));
        Assert.Equal(string.Empty, r.ComisionDeCategoria("NoExiste"));
    }

    [Fact]
    public async Task PeriodoSinMovimientosNoGeneraCategorias()
    {
        Facturacion r = (await Obtener(Json()))!;
        Assert.Empty(r.Registros);
        Assert.Empty(r.Categorias);
        Assert.Equal(0m, r.TotalFacturado);
    }
}
