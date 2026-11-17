using MiCachito.Mobile.Models.Entities;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// El % de comisión ya no es uno solo para todo el reporte: cada producto usa el configurado en Contabilidad CEDIS
/// (Prorrápidos/Rascas sin configurar = 0 %). El encabezado del PDF muestra «según producto» si los porcentajes difieren.
/// Lógica PURA: sin Android ni red.
/// </summary>
public class FacturacionComisionTextoTests
{
    private static Facturacion Reporte(decimal global, params (decimal venta, decimal? pct)[] filas)
    {
        var f = new Facturacion { ComisionPct = global };
        foreach (var (venta, pct) in filas)
        {
            f.Registros.Add(new RegistroFacturacion { Venta = venta, ComisionPct = pct });
        }
        return f;
    }

    [Fact]
    public void ProductosConPorcentajesDistintosIndicanSegunProducto()
    {
        Assert.Equal("según producto", Reporte(12m, (2400m, 12m), (20m, 0m)).ComisionTexto);
    }

    [Fact]
    public void ConPorcentajeUnicoSeMuestraEse()
    {
        Assert.Equal("12%", Reporte(0m, (2400m, 12m), (800m, 12m)).ComisionTexto);
    }

    [Fact]
    public void UnCeroEsUnPorcentajeValidoNoSeOculta()
    {
        Assert.Equal("0%", Reporte(12m, (20m, 0m), (100m, 0m)).ComisionTexto);
    }

    [Fact]
    public void FilasSinVentaNoCuentanParaElTexto()
    {
        Assert.Equal("12%", Reporte(0m, (2400m, 12m), (0m, 0m)).ComisionTexto);
    }

    [Fact]
    public void ConUnBackendAnteriorSinPorcentajePorRegistroUsaElGlobal()
    {
        Assert.Equal("10%", Reporte(10m, (100m, null), (200m, null)).ComisionTexto);
        Assert.Equal("12.5%", Reporte(12.5m).ComisionTexto);
    }
}
