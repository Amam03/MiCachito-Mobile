using System.Collections.Concurrent;
using System.Net;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Responses;

namespace MiCachito.Mobile.Services;

/// <summary>
/// Cómo debe presentarse una recarga según el estado que informa el BACKEND (E6.9). Nunca se
/// muestra éxito hasta que el backend lo confirma (<c>exitosa</c> o <c>conciliada_exitosa</c>).
/// </summary>
public enum ResultadoRecarga
{
    /// <summary>reservada, enviando, solicitada o pendiente: el backend sigue trabajando.</summary>
    Procesando,

    /// <summary>exitosa o conciliada_exitosa (confirmada por el backend).</summary>
    Exitosa,

    /// <summary>fallida, conciliada_fallida, rechazada o no_enviada: no se realizó ni se cobró.</summary>
    NoCompletada,

    /// <summary>reembolsada.</summary>
    Reembolsada,

    /// <summary>incierta: se está verificando; NO se debe repetir. Se puede pedir la recuperación.</summary>
    Verificando,

    /// <summary>Estado final que la app no conoce: se muestra el mensaje del backend sin afirmar nada más.</summary>
    Desconocido,
}

/// <summary>Traduce el estado del backend al <see cref="ResultadoRecarga"/> (sin inventar estados).</summary>
public static class EstadosRecarga
{
    public static ResultadoRecarga Clasificar(string? estado, bool estadoFinal)
    {
        switch (estado)
        {
            case "exitosa":
            case "conciliada_exitosa":
                return ResultadoRecarga.Exitosa;
            case "fallida":
            case "conciliada_fallida":
            case "rechazada":
            case "no_enviada":
                return ResultadoRecarga.NoCompletada;
            case "reembolsada":
                return ResultadoRecarga.Reembolsada;
            case "incierta":
                return ResultadoRecarga.Verificando;
            case "reservada":
            case "enviando":
            case "solicitada":
            case "pendiente":
                return ResultadoRecarga.Procesando;
        }

        // Estado nuevo o desconocido: lo que diga estado_final manda; nunca se interpreta como éxito.
        return estadoFinal ? ResultadoRecarga.Desconocido : ResultadoRecarga.Procesando;
    }
}

/// <summary>Resultado que ve la pantalla: la operación del backend más su presentación.</summary>
public sealed class ResultadoRecargaApp
{
    public required RecargaApi Recarga { get; init; }

    public ResultadoRecarga Estado => EstadosRecarga.Clasificar(Recarga.Estado, Recarga.EstadoFinal);

    /// <summary>Mensaje del backend (o un texto neutro si no lo envió).</summary>
    public string Mensaje => string.IsNullOrWhiteSpace(Recarga.Mensaje) ? "Consulta el estado de tu recarga." : Recarga.Mensaje!;

    /// <summary>Solo una operación incierta ofrece «Recuperar».</summary>
    public bool PuedeRecuperar => Estado == ResultadoRecarga.Verificando;

    public bool EsFinal => Recarga.EstadoFinal;

    /// <summary>
    /// true si la primera respuesta ya era una operación FINAL previa con la misma referencia: no se creó una recarga
    /// nueva, es el resultado de un intento anterior de esta misma compra.
    /// </summary>
    public bool EraOperacionAnterior { get; init; }
}

/// <summary>
/// No se pudo saber si la solicitud llegó al backend (sin conexión, timeout, 5xx). NO se duplicó nada: la referencia de
/// idempotencia se CONSERVA y, si el usuario reintenta con los mismos datos, se reutiliza.
/// </summary>
public sealed class RecargaResultadoDesconocidoException : Exception
{
    public RecargaResultadoDesconocidoException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Tiempo Aire contra el backend (E6.9): catálogo de proveedores, solicitud de recargas con
/// <c>referencia_idempotencia</c>, seguimiento del estado, recuperación e historial.
///
/// - Una referencia (UUID) POR INTENCIÓN de compra (proveedor + monto + teléfono). Mientras la operación no
///   sea final o su resultado sea desconocido, se REUTILIZA en cada reintento; al llegar a un estado final se descarta.
///   Es un singleton: las referencias pendientes viven entre pantallas.
/// - El doble toque se absorbe: dos llamadas idénticas simultáneas comparten una sola ejecución.
/// - Rechazos del backend (4xx) son definitivos; red/timeout/5xx son DESCONOCIDOS (no se pierde la referencia).
/// - No decide estados: los presenta tal como los informa el backend (estado y estado_final).
/// </summary>
public sealed class TiempoAireService
{
    /// <summary>Cada cuánto se consulta una recarga que no es final (3 a 5 s).</summary>
    public static readonly TimeSpan IntervaloPorDefecto = TimeSpan.FromSeconds(4);

    /// <summary>Tiempo máximo que una pantalla espera un estado final antes de dejar la operación en seguimiento.</summary>
    public static readonly TimeSpan EsperaMaximaPorDefecto = TimeSpan.FromSeconds(120);

    /// <summary>Vigencia de una referencia pendiente: pasado ese tiempo una compra nueva con los mismos datos usa otra.</summary>
    public static readonly TimeSpan VigenciaReferenciaPorDefecto = TimeSpan.FromMinutes(15);

    private const int FallosSeguidosMaximos = 8;

    private readonly IApiClient _api;
    private readonly TimeSpan _intervalo;
    private readonly TimeSpan _esperaMaxima;
    private readonly TimeSpan _vigenciaReferencia;
    private readonly Func<TimeSpan, CancellationToken, Task> _esperar;
    private readonly Func<DateTimeOffset> _ahora;
    private readonly Func<string> _nuevaReferencia;
    private readonly Func<string?> _alcance;

    private readonly ConcurrentDictionary<string, (string Referencia, DateTimeOffset Creada)> _referencias = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<ResultadoRecargaApp>>> _enVuelo = new();
    private readonly SemaphoreSlim _candadoCatalogo = new(1, 1);
    private IReadOnlyList<ProveedorTiempoAireApi>? _catalogo;

    /// <param name="alcance">
    /// Identifica al billetero de la sesión: las referencias pendientes de un billetero nunca se reutilizan con otro
    /// (si cambia la sesión, una compra con los mismos datos usa otra referencia).
    /// </param>
    public TiempoAireService(IApiClient api, Func<string?>? alcance = null)
        : this(api, IntervaloPorDefecto, EsperaMaximaPorDefecto, VigenciaReferenciaPorDefecto, Task.Delay,
            () => DateTimeOffset.UtcNow, () => Guid.NewGuid().ToString("N"), alcance)
    {
    }

    /// <summary>Constructor de pruebas: tiempos, reloj y generador de referencias inyectables.</summary>
    internal TiempoAireService(
        IApiClient api,
        TimeSpan intervalo,
        TimeSpan esperaMaxima,
        TimeSpan vigenciaReferencia,
        Func<TimeSpan, CancellationToken, Task> esperar,
        Func<DateTimeOffset> ahora,
        Func<string> nuevaReferencia,
        Func<string?>? alcance = null)
    {
        _api = api;
        _intervalo = intervalo;
        _esperaMaxima = esperaMaxima;
        _vigenciaReferencia = vigenciaReferencia;
        _esperar = esperar;
        _ahora = ahora;
        _nuevaReferencia = nuevaReferencia;
        _alcance = alcance ?? (() => null);
    }

    /// <summary>Cantidad de referencias conservadas (operaciones no finales o de resultado desconocido).</summary>
    public int ReferenciasPendientes => _referencias.Count;

    // ================================================================
    //  Catálogo
    // ================================================================

    /// <summary>
    /// Proveedores y montos del backend (se conservan en memoria; <paramref name="forzar"/> vuelve a consultarlos).
    /// Si la consulta falla NO se inventa un catálogo: se lanza la excepción para que la pantalla ofrezca reintentar.
    /// </summary>
    public async Task<IReadOnlyList<ProveedorTiempoAireApi>> ObtenerProveedoresAsync(bool forzar = false, CancellationToken cancellationToken = default)
    {
        if (!forzar && _catalogo is not null)
        {
            return _catalogo;
        }

        await _candadoCatalogo.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forzar && _catalogo is not null)
            {
                return _catalogo;
            }

            var lista = await _api.GetAsync<List<ProveedorTiempoAireApi>>(ApiEndpoints.MobileTiempoAire.Proveedores, cancellationToken)
                .ConfigureAwait(false) ?? new List<ProveedorTiempoAireApi>();

            // Solo proveedores utilizables: con código y al menos un monto que se pueda vender.
            _catalogo = lista
                .Where(p => !string.IsNullOrWhiteSpace(p.CodigoProveedor))
                .Select(p =>
                {
                    p.Montos = MontosOfrecibles(p);
                    return p;
                })
                .Where(p => p.Montos.Count > 0)
                .ToList();
            return _catalogo;
        }
        finally
        {
            _candadoCatalogo.Release();
        }
    }

    /// <summary>
    /// Montos que se ofrecen al usuario: los del catálogo que el BACKEND marca como vendibles por TAECEL (<c>montos_vendibles</c>:
    /// equivalencia aprobada y vigente, el mismo criterio con el que crea la recarga). Nada se decide ni se inventa en la app.
    /// Si el backend no envía el campo (versión anterior) se conserva el catálogo completo y es la solicitud la que valida.
    /// En todo caso se descartan los montos no positivos.
    /// </summary>
    internal static List<decimal> MontosOfrecibles(ProveedorTiempoAireApi p)
    {
        IEnumerable<decimal> montos = p.Montos.Where(m => m > 0);
        if (p.MontosVendibles is not null)
        {
            var vendibles = p.MontosVendibles.ToHashSet();
            montos = montos.Where(vendibles.Contains);
        }

        return montos.Distinct().OrderBy(m => m).ToList();
    }

    /// <summary>Proveedor ya cargado por su id local (<c>id_app</c>); null si no existe o el catálogo no se ha cargado.</summary>
    public ProveedorTiempoAireApi? ObtenerProveedorCargado(int idApp)
        => _catalogo?.FirstOrDefault(p => p.IdApp == idApp);

    // ================================================================
    //  Recarga
    // ================================================================

    /// <summary>
    /// Solicita UNA recarga y la sigue hasta un estado final, hasta que quede incierta o hasta agotar la espera.
    /// </summary>
    /// <param name="progreso">Recibe cada estado intermedio informado por el backend.</param>
    /// <exception cref="ApiException">Rechazo definitivo del backend (mensaje en <see cref="ApiException.ServerMessage"/>).</exception>
    /// <exception cref="RecargaResultadoDesconocidoException">No se pudo confirmar si llegó; la referencia se conserva.</exception>
    public Task<ResultadoRecargaApp> RecargarAsync(
        string codigoProveedor,
        decimal monto,
        string telefono,
        IProgress<RecargaApi>? progreso = null,
        CancellationToken cancellationToken = default)
    {
        string tel = SoloDigitos(telefono);
        if (string.IsNullOrWhiteSpace(codigoProveedor) || monto <= 0 || tel.Length != 10)
        {
            throw new ArgumentException("Proveedor, monto y teléfono de 10 dígitos son obligatorios.");
        }

        string identidad = Identidad(codigoProveedor, monto, tel);
        var enCurso = _enVuelo.GetOrAdd(
            identidad,
            _ => new Lazy<Task<ResultadoRecargaApp>>(() => EjecutarYLiberarAsync(identidad, codigoProveedor, monto, tel, progreso, cancellationToken)));
        return enCurso.Value;
    }

    private async Task<ResultadoRecargaApp> EjecutarYLiberarAsync(
        string identidad, string codigo, decimal monto, string telefono, IProgress<RecargaApi>? progreso, CancellationToken ct)
    {
        try
        {
            return await SolicitarYSeguirAsync(identidad, codigo, monto, telefono, progreso, ct).ConfigureAwait(false);
        }
        finally
        {
            _enVuelo.TryRemove(identidad, out _);
        }
    }

    private async Task<ResultadoRecargaApp> SolicitarYSeguirAsync(
        string identidad, string codigo, decimal monto, string telefono, IProgress<RecargaApi>? progreso, CancellationToken ct)
    {
        string referencia = ReferenciaDe(identidad);
        var cuerpo = new SolicitudRecargaApi
        {
            CodigoProveedor = codigo,
            Monto = monto,
            Telefono = telefono,
            ReferenciaIdempotencia = referencia,
        };

        RecargaApi? creada;
        try
        {
            creada = await _api.PostAsync<RecargaApi>(ApiEndpoints.MobileTiempoAire.Recargas, cuerpo, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // cancelación del usuario: la referencia se conserva
        }
        catch (ApiException ex) when (EsRechazoDefinitivo(ex))
        {
            _referencias.TryRemove(identidad, out _);
            throw;
        }
        catch (Exception ex) when (ex is ApiException || ex is HttpRequestException || ex is OperationCanceledException || ex is IOException)
        {
            // Timeout, sin conexión, 5xx o respuesta ilegible: el backend pudo haber registrado la operación.
            throw new RecargaResultadoDesconocidoException(
                "No pudimos confirmar si tu recarga se registró. Vuelve a intentarlo con los mismos datos: no se duplicará.", ex);
        }

        if (creada is null || creada.IdTransaccion <= 0)
        {
            throw new RecargaResultadoDesconocidoException(
                "No pudimos confirmar si tu recarga se registró. Vuelve a intentarlo con los mismos datos: no se duplicará.");
        }

        bool eraAnterior = string.Equals(creada.Creacion, "existente", StringComparison.Ordinal) && creada.EstadoFinal;
        var resultado = await SeguirAsync(creada, progreso, ct).ConfigureAwait(false);
        if (resultado.EsFinal)
        {
            _referencias.TryRemove(identidad, out _);
        }

        return new ResultadoRecargaApp { Recarga = resultado.Recarga, EraOperacionAnterior = eraAnterior };
    }

    /// <summary>
    /// Sigue una recarga ya creada: consulta GET recargas/{id} cada 3–5 s mientras no sea final. Se detiene al llegar a un
    /// estado final, ante una operación incierta (la verifica el backend) o al agotar la espera máxima.
    /// </summary>
    /// <param name="seguirSiIncierta">true tras pedir la recuperación: sigue consultando aunque la operación esté incierta.</param>
    public async Task<ResultadoRecargaApp> SeguirAsync(
        RecargaApi inicial,
        IProgress<RecargaApi>? progreso = null,
        CancellationToken cancellationToken = default,
        bool seguirSiIncierta = false)
    {
        var actual = inicial;
        progreso?.Report(actual);
        TimeSpan esperado = TimeSpan.Zero;
        int fallos = 0;

        while (!actual.EstadoFinal
               && DebeSeguir(EstadosRecarga.Clasificar(actual.Estado, actual.EstadoFinal), seguirSiIncierta)
               && esperado < _esperaMaxima)
        {
            await _esperar(_intervalo, cancellationToken).ConfigureAwait(false);
            esperado += _intervalo;
            try
            {
                var nueva = await _api.GetAsync<RecargaApi>(string.Format(ApiEndpoints.MobileTiempoAire.Recarga, actual.IdTransaccion), cancellationToken)
                    .ConfigureAwait(false);
                if (nueva is not null)
                {
                    actual = nueva;
                    progreso?.Report(actual);
                }

                fallos = 0;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is IOException
                                       || (ex is ApiException api && !EsRechazoDefinitivo(api)))
            {
                // Una consulta perdida no cambia nada: la operación sigue en el backend. Se reintenta.
                if (++fallos >= FallosSeguidosMaximos)
                {
                    break;
                }
            }
        }

        return new ResultadoRecargaApp { Recarga = actual };
    }

    /// <summary>
    /// Pide al backend que adelante la recuperación de una recarga INCIERTA. No reenvía nada a TAECEL ni crea una recarga nueva;
    /// el estado real se obtiene después con <see cref="SeguirAsync"/>/<see cref="ConsultarAsync"/>.
    /// </summary>
    public async Task<RecargaApi> RecuperarAsync(long idTransaccion, CancellationToken cancellationToken = default)
    {
        var r = await _api.PostAsync<RecargaApi>(string.Format(ApiEndpoints.MobileTiempoAire.Recuperar, idTransaccion), null, cancellationToken)
            .ConfigureAwait(false);
        return r ?? throw new ApiException(HttpStatusCode.BadGateway, "El servidor devolvió una respuesta vacía.");
    }

    /// <summary>Estado actual de una recarga propia.</summary>
    public async Task<RecargaApi> ConsultarAsync(long idTransaccion, CancellationToken cancellationToken = default)
    {
        var r = await _api.GetAsync<RecargaApi>(string.Format(ApiEndpoints.MobileTiempoAire.Recarga, idTransaccion), cancellationToken)
            .ConfigureAwait(false);
        return r ?? throw new ApiException(HttpStatusCode.BadGateway, "El servidor devolvió una respuesta vacía.");
    }

    /// <summary>Historial propio de recargas (más reciente primero; cursor <c>antes_id</c>).</summary>
    public async Task<HistorialRecargasApi> ListarAsync(int? limite = null, long? antesId = null, string? estado = null, CancellationToken cancellationToken = default)
    {
        var partes = new List<string>();
        if (limite is > 0)
        {
            partes.Add($"limite={limite}");
        }

        if (antesId is > 0)
        {
            partes.Add($"antes_id={antesId}");
        }

        if (!string.IsNullOrWhiteSpace(estado))
        {
            partes.Add($"estado={Uri.EscapeDataString(estado)}");
        }

        string ruta = partes.Count == 0 ? ApiEndpoints.MobileTiempoAire.Recargas : ApiEndpoints.MobileTiempoAire.Recargas + "?" + string.Join("&", partes);
        return await _api.GetAsync<HistorialRecargasApi>(ruta, cancellationToken).ConfigureAwait(false) ?? new HistorialRecargasApi();
    }

    // ================================================================
    //  Apoyo
    // ================================================================

    /// <summary>Referencia vigente de la intención (la crea si no existe o si caducó).</summary>
    private string ReferenciaDe(string identidad)
    {
        var ahora = _ahora();
        var par = _referencias.AddOrUpdate(
            identidad,
            _ => (_nuevaReferencia(), ahora),
            (_, previo) => ahora - previo.Creada > _vigenciaReferencia ? (_nuevaReferencia(), ahora) : previo);
        return par.Referencia;
    }

    /// <summary>Referencia pendiente de una intención (solo para pantallas/pruebas); null si no hay.</summary>
    public string? ReferenciaPendiente(string codigoProveedor, decimal monto, string telefono)
        => _referencias.TryGetValue(Identidad(codigoProveedor, monto, SoloDigitos(telefono)), out var p) ? p.Referencia : null;

    private string Identidad(string codigoProveedor, decimal monto, string telefono)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{_alcance()}|{codigoProveedor}|{monto:0.00}|{telefono}");

    private static bool DebeSeguir(ResultadoRecarga clase, bool seguirSiIncierta)
        => clase == ResultadoRecarga.Procesando || (seguirSiIncierta && clase == ResultadoRecarga.Verificando);

    /// <summary>4xx del backend (salvo 408 y 429) = el backend NO aceptó la solicitud: no hay nada que recuperar.</summary>
    private static bool EsRechazoDefinitivo(ApiException ex)
    {
        int c = (int)ex.StatusCode;
        return c >= 400 && c < 500 && c != 408 && c != 429;
    }

    private static string SoloDigitos(string? texto)
        => new((texto ?? string.Empty).Where(char.IsDigit).ToArray());
}
