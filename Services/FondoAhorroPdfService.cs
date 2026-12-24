using System.Globalization;
using SkiaSharp;
using MiCachito.Mobile.Models.Entities;

namespace MiCachito.Mobile.Services;

/// <summary>
/// Genera el PDF "Reporte de Fondo de Ahorro" (mockup 9.2 contenido
/// pdf) con SkiaSharp, siguiendo el patrón de EstadoDeCuentaPdfService:
/// página carta 612×792, logo, título + subtítulo con el periodo real,
/// titular real (desde la Fase 2, del backend), tabla de movimientos
/// con encabezado azul #3A21DC (Fecha | Folio | Origen | Descripción |
/// Monto) con las filas del periodo, barra roja de Total y pie
/// institucional #060651.
/// </summary>
public class FondoAhorroPdfService
{
    /// <summary>Ancho carta en puntos.</summary>
    private const float Ancho = 612f;

    /// <summary>Alto carta en puntos.</summary>
    private const float Alto = 792f;

    /// <summary>Alto de línea de texto normal (pt).</summary>
    private const float Linea = 13.5f;

    /// <summary>Azul de los encabezados de tabla (#3A21DC, como Estado de Cuenta).</summary>
    private static readonly SKColor AzulTabla = new(0x3A, 0x21, 0xDC);

    /// <summary>Azul del pie de página y de la barra de Total (#060651).</summary>
    private static readonly SKColor AzulPie = new(0x06, 0x06, 0x51);

    /// <summary>Genera el PDF del Fondo de Ahorro y devuelve su ruta absoluta.</summary>
    public Task<string> GenerarAsync(FondoAhorro fondo)
    {
        string nombre = $"fondo-ahorro-{fondo.FechaFin:dd}-{MesCorto(fondo.FechaFin)}-{fondo.FechaFin:yyyy}.pdf";
        string dir = FileSystem.AppDataDirectory;
        string ruta = Path.Combine(dir, nombre);

        using var archivo = new SKFileWStream(ruta);
        using var documento = SKDocument.CreatePdf(archivo);
        using SKCanvas canvas = documento.BeginPage(Ancho, Alto);

        using var fuenteNormal = new SKPaint
        {
            Color = SKColors.Black,
            TextSize = 9.5f,
            IsAntialias = true,
        };
        using var fuenteNegrita = new SKPaint
        {
            Color = SKColors.Black,
            TextSize = 9.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName(null, SKTypefaceStyle.Bold),
        };
        using var fuenteTitulo = new SKPaint
        {
            Color = SKColors.Black,
            TextSize = 14f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName(null, SKTypefaceStyle.Bold),
        };
        using var fuenteBlanca = new SKPaint
        {
            Color = SKColors.White,
            TextSize = 8.5f,
            IsAntialias = true,
        };
        using var fuenteBlancaNegrita = new SKPaint
        {
            Color = SKColors.White,
            TextSize = 8.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName(null, SKTypefaceStyle.Bold),
        };

        float y = 20f;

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

        // ── Título + subtítulo con el periodo real ────────────────────
        DibujarCentrado(canvas, fuenteTitulo, "Reporte de Fondo de Ahorro", y);
        y += 18f;
        string desde = FormatoFecha(fondo.FechaInicio);
        string hasta = FormatoFecha(fondo.FechaFin);
        DibujarCentrado(canvas, fuenteNegrita, $"Del {desde} al {hasta}", y);
        y += 22f;

        // ── Datos del titular ─────────────────────────────────────────
        DibujarTexto(canvas, fuenteNegrita, $"Titular: {Vacio(fondo.Titular)}", 34f, y);
        y += Linea + 12f;

        // ── Tabla de movimientos (encabezado azul, 4 columnas) ───────
        y = TablaMovimientos(canvas, fondo, y, fuenteNormal, fuenteBlancaNegrita);

        // ── Barra roja de Total ───────────────────────────────────────
        y += 14f;
        using var barraTotal = new SKPaint { Color = AzulPie, Style = SKPaintStyle.Fill };
        canvas.DrawRect(SKRect.Create(34f, y, Ancho - 68f, 20f), barraTotal);
        DibujarTexto(canvas, fuenteBlancaNegrita, "Total:", 40f, y + 14f);
        DibujarDerecha(canvas, fuenteBlancaNegrita, Moneda(fondo.Total), Ancho - 40f, y + 14f);

        // ── Pie con fondo azul (mismo institucional) ──────────────────
        using var fondoPie = new SKPaint { Color = AzulPie, Style = SKPaintStyle.Fill };
        canvas.DrawRect(SKRect.Create(0f, Alto - 74f, Ancho, 74f), fondoPie);

        float yPie = Alto - 48f;
        DibujarCentrado(canvas, fuenteBlancaNegrita, "Comercializadora de la Suerte S.A de C.V", yPie);
        yPie += Linea;
        DibujarCentrado(canvas, fuenteBlanca, "Calle Segunda Ote. Sur, Col. Centro, C.P. 29000, Tuxtla Gutiérrez, Chis.", yPie);
        yPie += Linea;
        DibujarCentrado(canvas, fuenteBlanca, "Teléfono: (961) 6120235", yPie);

        documento.EndPage();
        documento.Close();

        return Task.FromResult(ruta);
    }

    /// <summary>
    /// Dibuja la tabla de movimientos: barra de encabezado roja con las
    /// 5 columnas (Fecha, Folio, Origen, Descripción, Monto) y las filas
    /// del periodo con monto con signo (aportación +, retiro −).
    /// </summary>
    private static float TablaMovimientos(
        SKCanvas canvas,
        FondoAhorro fondo,
        float y,
        SKPaint fuenteNormal,
        SKPaint fuenteBlancaNegrita)
    {
        using var barra = new SKPaint { Color = AzulTabla, Style = SKPaintStyle.Fill };
        using var borde = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1f };
        canvas.DrawRect(SKRect.Create(34f, y, Ancho - 68f, 16f), barra);
        canvas.DrawRect(SKRect.Create(34f, y, Ancho - 68f, 16f), borde);

        // Columnas: Fecha | Folio | Origen | Descripción | Monto
        float[] xs = { 36f, 120f, 190f, 270f, Ancho - 36f };
        string[] titulos = { "Fecha", "Folio", "Origen", "Descripción", "Monto" };
        for (int i = 0; i < titulos.Length; i++)
        {
            if (i == titulos.Length - 1)
            {
                DibujarDerecha(canvas, fuenteBlancaNegrita, titulos[i], xs[i], y + 11.5f);
            }
            else
            {
                DibujarTexto(canvas, fuenteBlancaNegrita, titulos[i], xs[i], y + 11.5f);
            }
        }

        y += 16f + 8f;

        // Filas de movimientos del periodo (del backend, Fase 2)
        foreach (MovimientoFondoAhorro m in fondo.Movimientos)
        {
            DibujarTexto(canvas, fuenteNormal, m.Fecha.ToString("dd-MM-yyyy", CultureInfo.CurrentCulture), xs[0], y);
            DibujarTexto(canvas, fuenteNormal, m.Folio, xs[1], y);
            DibujarTexto(canvas, fuenteNormal, m.Origen, xs[2], y);
            DibujarTexto(canvas, fuenteNormal, Recortar(m.Descripcion, xs[3], xs[4] - xs[3] - 8f, fuenteNormal), xs[3], y);
            DibujarDerecha(canvas, fuenteNormal, Moneda(m.Monto), xs[4], y);
            y += Linea;
        }

        return y;
    }

    /// <summary>Recorta el texto con elipsis si excede el ancho de la columna.</summary>
    private static string Recortar(string texto, float x, float ancho, SKPaint fuente)
    {
        if (string.IsNullOrWhiteSpace(texto) || fuente.MeasureText(texto) <= ancho)
        {
            return texto;
        }

        const string elipsis = "...";
        float anchoElipsis = fuente.MeasureText(elipsis);
        string acumulado = string.Empty;
        foreach (char c in texto)
        {
            if (fuente.MeasureText(acumulado + c) + anchoElipsis > ancho)
            {
                return acumulado + elipsis;
            }
            acumulado += c;
        }

        return acumulado;
    }

    /// <summary>Fecha en formato de pantalla: "29-octubre-2025".</summary>
    private static string FormatoFecha(DateTime d) =>
        Helpers.FormatosFecha.FechaArchivo(d);

    /// <summary>Mes corto para el nombre del archivo: "octubre" → "octubre".</summary>
    private static string MesCorto(DateTime d) =>
        Helpers.FormatosFecha.MesEspanol(d);

    /// <summary>Texto o guion si está vacío (estado vacío, sin inventar datos).</summary>
    private static string Vacio(string texto) => string.IsNullOrWhiteSpace(texto) ? "—" : texto;

    /// <summary>
    /// Decimal formateado como moneda con signo: "$ 500.00" / "$ -500.00"
    /// (retiros con signo negativo, derivado del origen en el service).
    /// </summary>
    private static string Moneda(decimal v) =>
        $"$ {v.ToString("#,##0.00", CultureInfo.CurrentCulture)}";

    // ── Helpers de dibujo (mismos de EstadoDeCuentaPdfService) ──────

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
