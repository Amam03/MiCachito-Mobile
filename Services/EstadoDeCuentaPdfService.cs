using System.Globalization;
using SkiaSharp;
using MiCachito.Mobile.Models.Entities;

namespace MiCachito.Mobile.Services;

/// <summary>
/// Genera el PDF "Estado de Cuenta Informativo" (mockup 9.1 contenido
/// pdf) con SkiaSharp 1.57, reutilizando estructura/helpers de
/// ReciboPagoPdfService: página carta 612×792, logo Mi Cachito, título,
/// datos del vendedor a la izquierda y tabla resumen a la derecha,
/// tabla principal de sorteos con encabezado azul #3A21DC (7 columnas)
/// y PAGINACIÓN real (los sorteos que no caben pasan a página nueva),
/// totales y pie con fondo azul #060651 institucional.
/// FASE 4 (2026-09-22): datos REALES del endpoint (Vendedor/Plaza del
/// billetero de la sesión, conceptos y filas solo-consignación).
/// </summary>
public class EstadoDeCuentaPdfService
{
    /// <summary>Ancho carta en puntos.</summary>
    private const float Ancho = 612f;

    /// <summary>Alto carta en puntos.</summary>
    private const float Alto = 792f;

    /// <summary>Alto de línea de texto normal (pt).</summary>
    private const float Linea = 13.5f;

    /// <summary>Azul de los encabezados de tabla (#3A21DC, medido en el PDF ref).</summary>
    private static readonly SKColor AzulTabla = new(0x3A, 0x21, 0xDC);

    /// <summary>Azul del pie de página (#060651).</summary>
    private static readonly SKColor AzulPie = new(0x06, 0x06, 0x51);

    /// <summary>Genera el PDF del Estado de Cuenta y devuelve su ruta absoluta.</summary>
    public Task<string> GenerarAsync(EstadoCuenta estado)
    {
        string nombre = $"estado-cuenta-{estado.FechaEmision:dd-MM-yyyy}.pdf";
        string dir = FileSystem.AppDataDirectory;
        string ruta = Path.Combine(dir, nombre);

        using var archivo = new SKFileWStream(ruta);
        using var documento = SKDocument.CreatePdf(archivo);
        // El canvas de BeginPage NO se dispone con using (cada EndPage
        // destruye la página; el documento se cierra con Close) — mismo
        // pitfall documentado de FacturacionPdfService.
        SKCanvas canvas = documento.BeginPage(Ancho, Alto);
        float y = 20f;

        using var fuenteNormal = Fuente(SKColors.Black, 9.5f, false);
        using var fuenteNegrita = Fuente(SKColors.Black, 9.5f, true);
        using var fuenteTitulo = Fuente(SKColors.Black, 14f, true);
        using var fuenteBlanca = Fuente(SKColors.White, 8.5f, false);
        using var fuenteBlancaNegrita = Fuente(SKColors.White, 8.5f, true);

        y = DibujarEncabezado(canvas, estado, y, fuenteTitulo, fuenteNegrita, fuenteNormal);
        y = TablaSorteos(documento, ref canvas, estado, y, fuenteNormal, fuenteNegrita, fuenteBlancaNegrita);
        y = DibujarTotales(documento, ref canvas, estado, y, fuenteNegrita);
        y = DibujarTiempoAire(documento, ref canvas, estado, y, fuenteNormal, fuenteNegrita, fuenteBlancaNegrita);
        DibujarPie(canvas, fuenteBlancaNegrita, fuenteBlanca);

        documento.EndPage();
        documento.Close();

        return Task.FromResult(ruta);
    }

    /// <summary>Logo + título + datos del vendedor (izq.) + tabla resumen (der.).</summary>
    private static float DibujarEncabezado(
        SKCanvas canvas, EstadoCuenta estado, float y,
        SKPaint fuenteTitulo, SKPaint fuenteNegrita, SKPaint fuenteNormal)
    {
        // ── Encabezado: logo Mi Cachito (pequeño, a la izquierda) + nombre ─────────
        // El logo se dibuja ESCALADO a su rectángulo destino (antes se pintaba a tamaño real, 378×309 pt, y tapaba la página).
        const float AltoLogo = 54f;
        using SKBitmap? logo = CargarLogo();
        float xNombre = 34f;
        if (logo is not null)
        {
            float wLogo = logo.Width * (AltoLogo / logo.Height);
            using var pincelLogo = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            canvas.DrawBitmap(logo, SKRect.Create(34f, y, wLogo, AltoLogo), pincelLogo);
            xNombre = 34f + wLogo + 8f;
        }

        // El logo nuevo ya incluye el nombre: el texto solo se usa si el logo no está disponible.
        if (logo is null)
        {
            DibujarTexto(canvas, fuenteTitulo, "Mi Cachito", xNombre, y + AltoLogo / 2f + 5f);
        }
        y += AltoLogo + 16f;

        // ── Título ────────────────────────────────────────────────────
        DibujarCentrado(canvas, fuenteTitulo, "Estado de Cuenta Informativo", y);
        y += 20f;

        // ── Datos del vendedor (izquierda) + resumen (derecha) ────────
        float yIzq = y;
        DibujarTexto(canvas, fuenteNegrita, $"Fecha de Emisión: {estado.FechaEmision:dd-MM-yyyy}", 34f, yIzq);
        yIzq += Linea;
        DibujarTexto(canvas, fuenteNormal, $"Vendedor: {estado.Vendedor}", 34f, yIzq);
        yIzq += Linea;
        DibujarTexto(canvas, fuenteNormal, $"Plaza: {estado.Plaza}", 34f, yIzq);
        yIzq += Linea;

        float xResumen = 330f;
        float yRes = y;
        DibujarTexto(canvas, fuenteNegrita, "Concepto", xResumen, yRes);
        DibujarDerecha(canvas, fuenteNegrita, "Monto", Ancho - 36f, yRes);
        yRes += Linea + 2f;
        foreach ((string etiqueta, decimal monto) in ResumenFilas(estado))
        {
            DibujarTexto(canvas, fuenteNormal, etiqueta, xResumen, yRes);
            DibujarDerecha(canvas, fuenteNormal, Moneda(monto), Ancho - 36f, yRes);
            yRes += Linea;
        }

        return Math.Max(yIzq, yRes) + 12f;
    }

    /// <summary>Filas del bloque resumen (izquierda del PDF y pantalla).</summary>
    private static IReadOnlyList<(string Etiqueta, decimal Monto)> ResumenFilas(EstadoCuenta estado) => new List<(string, decimal)>
    {
        ("Fondo de Ahorro", estado.FondoDeAhorro),
        ("Fideicomiso", estado.Fideicomiso),
        ("Pagarés", estado.Pagares),
        ("Bolsa Electrónica", estado.BolsaElectronica),
        ("Garantía Total", estado.GarantiaTotal),
        ("Capacidad de Crédito", estado.CapacidadDeCredito),
    };

    /// <summary>
    /// Dibuja la tabla principal: barra de encabezado roja con las 7
    /// columnas (Sorteo, Fecha, Cantidad, Vencido, Consigna, Pagos,
    /// Total) y las filas de sorteos con PAGINACIÓN por fila (la que
    /// no cabe pasa a página nueva con encabezado repetido).
    /// FASE 4: filas reales del endpoint (solo consignaciones).
    /// </summary>
    private static float TablaSorteos(
        SKDocument documento,
        ref SKCanvas canvas,
        EstadoCuenta estado,
        float y,
        SKPaint fuenteNormal,
        SKPaint fuenteNegrita,
        SKPaint fuenteBlancaNegrita)
    {
        // Columnas: Sorteo | Fecha (izquierda) y Cantidad | Vencido | Consigna | Pagos | Total (alineadas a la DERECHA en xs[2..6]).
        // Separación suficiente para importes de hasta 6 cifras sin que se monten entre columnas.
        float[] xs = ColumnasTabla;

        bool sinEncabezado = true;
        foreach (SorteoEstadoCuenta s in estado.Sorteos)
        {
            if (sinEncabezado || y + Linea > Alto - 140f)
            {
                if (!sinEncabezado)
                {
                    NuevaPagina(documento, ref canvas, ref y);
                }
                DibujarEncabezadoTabla(canvas, xs, y, fuenteBlancaNegrita);
                y += 16f + 8f;
                sinEncabezado = false;
            }

            DibujarTexto(canvas, fuenteNegrita, Recortar(fuenteNegrita, s.Sorteo, xs[1] - xs[0] - 10f), xs[0], y);
            DibujarTexto(canvas, fuenteNormal, s.FechaCorta, xs[1], y);
            DibujarDerecha(canvas, fuenteNormal, s.CantidadTexto, xs[2], y);
            DibujarDerecha(canvas, fuenteNormal, Moneda(s.Vencido), xs[3], y);
            DibujarDerecha(canvas, fuenteNormal, Moneda(s.Consigna), xs[4], y);
            DibujarDerecha(canvas, fuenteNormal, Moneda(s.Pagos), xs[5], y);
            DibujarDerecha(canvas, fuenteNegrita, Moneda(s.Total), xs[6], y);
            // Separador tenue entre filas para que la tabla no se vea amontonada.
            using var separador = new SKPaint { Color = new SKColor(0xDD, 0xDD, 0xDD), Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f };
            canvas.DrawLine(34f, y + 5.5f, Ancho - 34f, y + 5.5f, separador);
            y += Linea + 5f;
        }

        // Sin sorteos: solo el encabezado (respaldo, p. ej. billetero
        // sin consignaciones vivas).
        if (sinEncabezado)
        {
            DibujarEncabezadoTabla(canvas, xs, y, fuenteBlancaNegrita);
            y += 16f + 8f;
        }

        return y;
    }

    /// <summary>
    /// Posiciones de la tabla: Sorteo y Fecha (x de inicio) y bordes DERECHOS de Cantidad, Vencido, Consigna, Pagos y Total.
    /// Área útil 36–576 pt.
    /// </summary>
    private static readonly float[] ColumnasTabla = { 36f, 212f, 316f, 382f, 448f, 514f, 576f };

    /// <summary>Recorta el texto con «…» para que no invada la columna siguiente.</summary>
    private static string Recortar(SKPaint fuente, string texto, float anchoMax)
    {
        if (fuente.MeasureText(texto) <= anchoMax)
        {
            return texto;
        }

        while (texto.Length > 1 && fuente.MeasureText(texto + "…") > anchoMax)
        {
            texto = texto[..^1];
        }

        return texto.TrimEnd() + "…";
    }

    /// <summary>Barra de encabezado roja con los 7 títulos (repetida por página).</summary>
    private static void DibujarEncabezadoTabla(SKCanvas canvas, float[] xs, float y, SKPaint fuenteBlancaNegrita)
    {
        using var barra = new SKPaint { Color = AzulTabla, Style = SKPaintStyle.Fill };
        using var borde = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1f };
        canvas.DrawRect(SKRect.Create(34f, y, Ancho - 68f, 16f), barra);
        canvas.DrawRect(SKRect.Create(34f, y, Ancho - 68f, 16f), borde);

        string[] titulos = { "Sorteo", "Fecha", "Cantidad", "Vencido", "Consigna", "Pagos", "Total" };
        for (int i = 0; i < titulos.Length; i++)
        {
            // Sorteo y Fecha a la izquierda; las columnas numéricas alineadas a la derecha, igual que sus importes.
            if (i >= 2)
            {
                DibujarDerecha(canvas, fuenteBlancaNegrita, titulos[i], xs[i], y + 11.5f);
            }
            else
            {
                DibujarTexto(canvas, fuenteBlancaNegrita, titulos[i], xs[i], y + 11.5f);
            }
        }
    }

    /// <summary>Totales generales al pie de la tabla (Vencido/Consigna/Pagos/Total).</summary>
    private static float DibujarTotales(
        SKDocument documento, ref SKCanvas canvas, EstadoCuenta estado, float y, SKPaint fuenteNegrita)
    {
        y += 4f;
        if (y + Linea * 5f > Alto - 74f)
        {
            NuevaPagina(documento, ref canvas, ref y);
        }
        DibujarDerecha(canvas, fuenteNegrita, $"Vencido: {Moneda(estado.VencidoTotal)}", Ancho - 36f, y);
        y += Linea;
        DibujarDerecha(canvas, fuenteNegrita, $"Consigna: {Moneda(estado.ConsignaTotal)}", Ancho - 36f, y);
        y += Linea;
        DibujarDerecha(canvas, fuenteNegrita, $"Pagos: {Moneda(estado.PagosTotal)}", Ancho - 36f, y);
        y += Linea;
        DibujarDerecha(canvas, fuenteNegrita, $"Total: {Moneda(estado.TotalFinal)}", Ancho - 36f, y);
        return y + Linea;
    }

    /// <summary>Sección independiente de Tiempo Aire (crédito TAE); no forma parte del Total anterior.</summary>
    private static float DibujarTiempoAire(
        SKDocument documento, ref SKCanvas canvas, EstadoCuenta estado, float y, SKPaint fuenteNormal, SKPaint fuenteNegrita, SKPaint fuenteBlancaNegrita)
    {
        TiempoAireEstadoCuenta? t = estado.TiempoAire;
        if (t is null)
        {
            return y;
        }

        y += Linea;
        if (y + Linea * (9f + t.Pagares.Count) > Alto - 74f)
        {
            NuevaPagina(documento, ref canvas, ref y);
        }

        // Tabla TAE: barra azul "Tiempo Aire (TAE) | Monto" + filas con separador.
        using (var barra = new SKPaint { Color = AzulTabla, Style = SKPaintStyle.Fill })
        using (var borde = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1f })
        {
            canvas.DrawRect(SKRect.Create(34f, y, Ancho - 68f, 16f), barra);
            canvas.DrawRect(SKRect.Create(34f, y, Ancho - 68f, 16f), borde);
        }
        DibujarTexto(canvas, fuenteBlancaNegrita, "Tiempo Aire (TAE)", 36f, y + 11.5f);
        DibujarDerecha(canvas, fuenteBlancaNegrita, "Monto", Ancho - 36f, y + 11.5f);
        y += 16f + 8f;

        var filas = new List<(string Titulo, decimal Valor, bool Negrita)>();
        foreach (PagareTaeEstadoCuenta p in t.Pagares)
        {
            filas.Add(($"Pagaré {p.Folio} (vence {p.Vencimiento})", p.Importe, false));
        }
        filas.Add(("Autorizado", t.Autorizado, false));
        filas.Add(("Consumo", t.Consumido, false));
        filas.Add(("Abonos", t.Abonado, false));
        filas.Add(("Reservado", t.Reservado, false));
        filas.Add(("Disponible", t.Disponible, false));
        filas.Add(("Adeudo TAE", t.Adeudo, true));

        using var separador = new SKPaint { Color = new SKColor(0xDD, 0xDD, 0xDD), Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f };
        foreach ((string titulo, decimal valor, bool negrita) in filas)
        {
            SKPaint fuente = negrita ? fuenteNegrita : fuenteNormal;
            DibujarTexto(canvas, fuente, titulo, 36f, y);
            DibujarDerecha(canvas, fuente, Moneda(valor), Ancho - 36f, y);
            canvas.DrawLine(34f, y + 5.5f, Ancho - 34f, y + 5.5f, separador);
            y += Linea + 5f;
        }
        return y;
    }

    /// <summary>Pie con fondo azul institucional (solo en la página final).</summary>
    private static void DibujarPie(SKCanvas canvas, SKPaint fuenteBlancaNegrita, SKPaint fuenteBlanca)
    {
        using var fondoPie = new SKPaint { Color = AzulPie, Style = SKPaintStyle.Fill };
        canvas.DrawRect(SKRect.Create(0f, Alto - 74f, Ancho, 74f), fondoPie);

        float yPie = Alto - 48f;
        DibujarCentrado(canvas, fuenteBlancaNegrita, "Comercializadora de la Suerte S.A de C.V", yPie);
        yPie += Linea;
        DibujarCentrado(canvas, fuenteBlanca, "Calle Segunda Ote. Sur, Col. Centro, C.P. 29000, Tuxtla Gutiérrez, Chis.", yPie);
        yPie += Linea;
        DibujarCentrado(canvas, fuenteBlanca, "Teléfono: (961) 6120235", yPie);
    }

    /// <summary>
    /// FASE 4: cierra la página actual y abre una nueva con margen
    /// superior estándar; el pie institucional se dibuja solo en la
    /// página final.
    /// </summary>
    private static void NuevaPagina(SKDocument documento, ref SKCanvas canvas, ref float y)
    {
        documento.EndPage();
        canvas = documento.BeginPage(Ancho, Alto);
        y = 30f;
    }

    /// <summary>Factoría de fuentes (evita repetir el inicializador).</summary>
    private static SKPaint Fuente(SKColor color, float tamano, bool negrita) => new()
    {
        Color = color,
        TextSize = tamano,
        IsAntialias = true,
        Typeface = negrita ? SKTypeface.FromFamilyName(null, SKTypefaceStyle.Bold) : null,
    };

    /// <summary>Decimal formateado como moneda: "$ 0.00".</summary>
    private static string Moneda(decimal v) =>
        $"$ {v.ToString("#,##0.00", CultureInfo.CurrentCulture)}";

    // ── Helpers de dibujo (mismos de ReciboPagoPdfService) ──────────

    private static SKBitmap? CargarLogo()
    {
        try
        {
            using Stream stream = FileSystem.OpenAppPackageFileAsync(
                "logo_ticket_pdf.png").GetAwaiter().GetResult();
            return SKBitmap.Decode(stream);
        }
        catch
        {
            return null;
        }
    }

    private static void DibujarTexto(SKCanvas canvas, SKPaint fuente, string texto, float x, float y)
        => canvas.DrawText(texto, x, y, fuente);

    private static void DibujarDerecha(SKCanvas canvas, SKPaint fuente, string texto, float xDerecha, float y)
    {
        float ancho = fuente.MeasureText(texto);
        canvas.DrawText(texto, xDerecha - ancho, y, fuente);
    }

    private static void DibujarCentrado(SKCanvas canvas, SKPaint fuente, string texto, float y)
    {
        float ancho = fuente.MeasureText(texto);
        canvas.DrawText(texto, (Ancho - ancho) / 2f, y, fuente);
    }
}
