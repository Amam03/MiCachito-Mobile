using System.Collections.ObjectModel;

namespace MiCachito.Mobile.Models.Entities;

/// <summary>
/// Reporte de Facturación (pestaña 3 de Reportes, mockups 9.3) construido
/// con los datos reales de GET api/mobile/reportes/facturacion: registros
/// del periodo (una fila por fecha|sorteo, en dinero) y agrupación por
/// CATEGORÍA con porcentajes calculados. Los totales son dinámicos
/// (derivados de los registros) — nunca fijos.
/// </summary>
public class Facturacion
{
    /// <summary>Inicio del periodo seleccionado por el usuario.</summary>
    public DateTime FechaInicio { get; set; }

    /// <summary>Fin del periodo seleccionado por el usuario.</summary>
    public DateTime FechaFin { get; set; }

    /// <summary>Nombre del vendedor (billetero de la sesión, del endpoint).</summary>
    public string Vendedor { get; set; } = string.Empty;

    /// <summary>Porcentaje de comisión del billetero (del endpoint; la ganancia ya viene calculada).</summary>
    public decimal ComisionPct { get; set; }

    /// <summary>Registros del periodo (una fila por fecha|sorteo, del backend).</summary>
    public ObservableCollection<RegistroFacturacion> Registros { get; } = new();

    /// <summary>Agrupación por categoría con montos y porcentajes calculados.</summary>
    public ObservableCollection<CategoriaFacturacion> Categorias { get; } = new();

    /// <summary>
    /// Texto del % de comisión para encabezados (PDF): el comisionado cambia por producto, así que si los registros con venta
    /// tienen porcentajes distintos se indica «según producto» en vez de mostrar uno solo; si todos coinciden (o el backend no
    /// envía el porcentaje por registro) se usa ese valor / el global del periodo.
    /// </summary>
    public string ComisionTexto
    {
        get
        {
            List<decimal> pcts = Registros
                .Where(r => r.Venta != 0 && r.ComisionPct.HasValue)
                .Select(r => r.ComisionPct!.Value)
                .Distinct()
                .ToList();
            if (pcts.Count > 1)
            {
                return "según producto";
            }
            decimal pct = pcts.Count == 1 ? pcts[0] : ComisionPct;
            return $"{pct:0.##}%";
        }
    }

    /// <summary>
    /// Comisión de UNA categoría para el PDF: el porcentaje que entrega el backend por registro (sale de la configuración de
    /// Contabilidad CEDIS o de los importes guardados del movimiento; nunca fijo). Un solo valor → «12%»; si los registros de la
    /// categoría tienen porcentajes distintos → «según producto»; sin registros con venta → vacío.
    /// </summary>
    public string ComisionDeCategoria(string categoria)
    {
        List<decimal> pcts = Registros
            .Where(r => r.Categoria == categoria && r.Venta != 0 && r.ComisionPct.HasValue)
            .Select(r => r.ComisionPct!.Value)
            .Distinct()
            .ToList();
        return pcts.Count switch
        {
            0 => string.Empty,
            1 => $"{pcts[0]:0.##}%",
            _ => "según producto",
        };
    }

    /// <summary>Total facturado del periodo (columna Venta).</summary>
    public decimal TotalFacturado => Registros.Sum(r => r.Venta);

    /// <summary>Subtotal de una categoría (columna Venta).</summary>
    public decimal Subtotal(string categoria) =>
        Registros.Where(r => r.Categoria == categoria).Sum(r => r.Venta);
}
