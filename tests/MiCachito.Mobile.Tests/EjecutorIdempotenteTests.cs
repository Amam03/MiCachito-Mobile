using System.Net;
using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Helpers;
using MiCachito.Mobile.Models.Responses;
using MiCachito.Mobile.Services.Idempotencia;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Ticket 2-23 (Mobile): idempotencia de ventas/devoluciones. Un timeout, una pérdida de conexión o un reintento
/// del usuario NO deben duplicar la operación: se conserva la MISMA clave y se consulta el resultado real.
/// </summary>
public class EjecutorIdempotenteTests
{
    private const string RutaCrear = "api/mobile/ventas/crear";
    private const string RutaDevolver = "api/mobile/ventas/devolver";

    private static readonly object PayloadVenta = new { items = new[] { new { id_billete = 11 }, new { id_billete = 12 } } };
    private static readonly object PayloadDevolucion = new { items = new[] { new { numero_billete = "0101", serie = "01", fraccion = 3 } } };

    // ── Doble de IApiClient: un "servidor" con respuestas guionadas ──────────────────────────────

    private sealed class ApiFalsa : IApiClient
    {
        public List<(string Ruta, string? Clave)> Posts { get; } = new();
        public List<string> Gets { get; } = new();
        public Queue<Func<object?>> RespuestasPost { get; } = new();
        public Queue<Func<OperacionIdempotenteApi?>> RespuestasGet { get; } = new();

        public Task<T?> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Las operaciones idempotentes deben enviar la cabecera.");

        public Task<T?> PostAsync<T>(string path, object? body, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Posts.Add((path, headers is not null && headers.TryGetValue(Constants.IdempotencyKeyHeader, out var k) ? k : null));
            return Task.FromResult((T?)RespuestasPost.Dequeue()());
        }

        public Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Gets.Add(path);
            return Task.FromResult((T?)(object?)RespuestasGet.Dequeue()());
        }

        public Task<T?> PutAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static EjecutorIdempotente Crear(ApiFalsa api, int esperaMaxSegundos = 60)
    {
        long ahoraMs = 0;
        return new EjecutorIdempotente(
            api,
            TimeSpan.FromSeconds(esperaMaxSegundos),
            TimeSpan.FromSeconds(3),
            (intervalo, _) => { ahoraMs += (long)intervalo.TotalMilliseconds; return Task.CompletedTask; },
            () => ahoraMs);
    }

    private static VentaCreadaApi Venta(int id = 700) => new() { IdVenta = id, Folio = $"V-{id}", Total = 60m };

    private static OperacionIdempotenteApi Op(string estado, VentaCreadaApi? venta = null, string? error = null)
    {
        JsonElement? respuesta = null;
        if (venta is not null)
        {
            respuesta = JsonSerializer.SerializeToElement(new
            {
                success = true,
                data = new { id_venta = venta.IdVenta, folio = venta.Folio, total = venta.Total },
                message = "ok",
            });
        }

        return new OperacionIdempotenteApi { Estado = estado, Respuesta = respuesta, Error = error, TipoRecurso = "venta" };
    }

    private static ApiException Rechazo(HttpStatusCode codigo, string mensaje) => new(codigo, mensaje);

    // ── 1. Operaciones exitosas ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Venta_exitosa_envia_un_uuid_en_la_cabecera_y_no_deja_pendientes()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => Venta());
        var ejecutor = Crear(api);

        VentaCreadaApi r = await ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.Equal("V-700", r.Folio);
        Assert.Single(api.Posts);
        Assert.True(Guid.TryParse(api.Posts[0].Clave, out _));
        Assert.Empty(api.Gets);
        Assert.Equal(0, ejecutor.PendientesCount);
    }

    [Fact]
    public async Task Devolucion_exitosa_tambien_envia_la_clave()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => new DevolucionCreadaApi { IdMovimiento = 9, Folio = "MA-1", Estatus = "pendiente" });
        var ejecutor = Crear(api);

        DevolucionCreadaApi r = await ejecutor.EjecutarAsync<DevolucionCreadaApi>("ventas.devolver", RutaDevolver, PayloadDevolucion);

        Assert.Equal("MA-1", r.Folio);
        Assert.True(Guid.TryParse(api.Posts[0].Clave, out _));
        Assert.Equal(0, ejecutor.PendientesCount);
    }

    // ── 2. Timeout DESPUÉS de que el backend guardó → se recupera sin volver a crear ─────────────

    [Fact]
    public async Task Timeout_tras_guardar_recupera_el_resultado_original_sin_un_segundo_post()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new TaskCanceledException("timeout", new TimeoutException()));
        api.RespuestasGet.Enqueue(() => Op("completada", Venta(321)));
        var ejecutor = Crear(api);
        var avisos = new List<string>();

        VentaCreadaApi r = await ejecutor.EjecutarAsync<VentaCreadaApi>(
            "ventas.crear", RutaCrear, PayloadVenta, new Progress<string>(avisos.Add));

        Assert.Equal(321, r.IdVenta);            // el resultado ORIGINAL del servidor
        Assert.Equal("V-321", r.Folio);
        Assert.Single(api.Posts);                // NO se volvió a crear
        Assert.Single(api.Gets);
        Assert.EndsWith(api.Posts[0].Clave!, api.Gets[0]); // se consultó con la MISMA clave
        Assert.Equal(0, ejecutor.PendientesCount);
        await Task.Delay(50); // Progress<T> publica de forma asíncrona
        Assert.Contains(EjecutorIdempotente.MensajeConfirmando, avisos);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(TimeoutException))]
    public async Task Perdida_de_conexion_se_trata_como_resultado_desconocido_y_se_consulta(Type tipoError)
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw (Exception)Activator.CreateInstance(tipoError, "red")!);
        api.RespuestasGet.Enqueue(() => Op("completada", Venta(5)));

        VentaCreadaApi r = await Crear(api).EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.Equal(5, r.IdVenta);
        Assert.Single(api.Posts);
    }

    [Fact]
    public async Task Servidor_en_proceso_se_vuelve_a_consultar_hasta_completarse()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("corte"));
        api.RespuestasGet.Enqueue(() => Op("en_proceso"));
        api.RespuestasGet.Enqueue(() => Op("en_proceso"));
        api.RespuestasGet.Enqueue(() => Op("completada", Venta(88)));

        VentaCreadaApi r = await Crear(api).EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.Equal(88, r.IdVenta);
        Assert.Single(api.Posts);
        Assert.Equal(3, api.Gets.Count);
    }

    [Fact]
    public async Task Un_5xx_es_desconocido_y_se_resuelve_consultando()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw Rechazo(HttpStatusCode.InternalServerError, "error"));
        api.RespuestasGet.Enqueue(() => Op("completada", Venta(6)));

        VentaCreadaApi r = await Crear(api).EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.Equal(6, r.IdVenta);
        Assert.Single(api.Posts);
    }

    [Fact]
    public async Task Respuesta_2xx_ilegible_es_desconocida_y_se_consulta()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw Rechazo(HttpStatusCode.OK, "El servidor devolvió una respuesta no válida."));
        api.RespuestasGet.Enqueue(() => Op("completada", Venta(7)));

        VentaCreadaApi r = await Crear(api).EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.Equal(7, r.IdVenta);
    }

    // ── 3. La MISMA clave en cada reintento mientras el resultado sea desconocido ────────────────

    [Fact]
    public async Task Resultado_desconocido_conserva_la_clave_y_el_reintento_la_reutiliza()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));   // 1er guardado
        for (int i = 0; i < 40; i++) api.RespuestasGet.Enqueue(() => throw new HttpRequestException("sigue sin red"));
        var ejecutor = Crear(api, esperaMaxSegundos: 9);

        var ex = await Assert.ThrowsAsync<ResultadoDesconocidoException>(
            () => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));
        Assert.Contains("No se ha duplicado nada", ex.Message);
        string clave1 = api.Posts[0].Clave!;
        Assert.Equal(1, ejecutor.PendientesCount);
        Assert.Equal(clave1, ejecutor.ClavePendiente("ventas.crear", PayloadVenta));

        // El usuario vuelve a pulsar el botón (mismos datos): vuelve la red y el servidor ya había guardado.
        api.RespuestasGet.Clear();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("aún sin red"));
        api.RespuestasGet.Enqueue(() => Op("completada", Venta(1)));
        VentaCreadaApi r = await ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.Equal(1, r.IdVenta);
        Assert.All(api.Posts, p => Assert.Equal(clave1, p.Clave));   // JAMÁS otra clave
        Assert.Contains(api.Gets, g => g.EndsWith(clave1));
        Assert.Equal(0, ejecutor.PendientesCount);
    }

    [Fact]
    public async Task Tres_intentos_con_resultado_desconocido_usan_siempre_la_misma_clave()
    {
        var api = new ApiFalsa();
        var ejecutor = Crear(api, esperaMaxSegundos: 3);
        for (int intento = 0; intento < 3; intento++)
        {
            api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
            for (int i = 0; i < 10; i++) api.RespuestasGet.Enqueue(() => throw new HttpRequestException("sin red"));
            await Assert.ThrowsAsync<ResultadoDesconocidoException>(
                () => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));
            api.RespuestasGet.Clear();
        }

        Assert.Equal(3, api.Posts.Count);
        Assert.Single(api.Posts.Select(p => p.Clave).Distinct());
    }

    [Fact]
    public async Task Datos_distintos_son_otra_intencion_con_otra_clave()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
        for (int i = 0; i < 10; i++) api.RespuestasGet.Enqueue(() => throw new HttpRequestException("x"));
        var ejecutor = Crear(api, esperaMaxSegundos: 3);
        await Assert.ThrowsAsync<ResultadoDesconocidoException>(
            () => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));
        api.RespuestasGet.Clear();

        api.RespuestasPost.Enqueue(() => Venta(2));
        await ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, new { items = new[] { new { id_billete = 99 } } });

        Assert.NotEqual(api.Posts[0].Clave, api.Posts[1].Clave);
        Assert.Equal(1, ejecutor.PendientesCount); // la primera sigue pendiente
    }

    // ── 4. El servidor nunca recibió la clave → reenvío UNA vez con la MISMA clave ───────────────

    [Fact]
    public async Task Si_el_servidor_confirma_que_nunca_la_recibio_se_reenvia_una_vez_con_la_misma_clave()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("se cayó antes de llegar"));
        api.RespuestasGet.Enqueue(() => throw Rechazo(HttpStatusCode.NotFound, "No existe una operacion con esa clave: la solicitud no llego al servidor; puede reintentarse con la misma clave."));
        api.RespuestasPost.Enqueue(() => Venta(44));
        var avisos = new List<string>();

        VentaCreadaApi r = await Crear(api).EjecutarAsync<VentaCreadaApi>(
            "ventas.crear", RutaCrear, PayloadVenta, new Progress<string>(avisos.Add));

        Assert.Equal(44, r.IdVenta);
        Assert.Equal(2, api.Posts.Count);
        Assert.Equal(api.Posts[0].Clave, api.Posts[1].Clave);
        await Task.Delay(50);
        Assert.Contains(EjecutorIdempotente.MensajeReenviando, avisos);
    }

    [Fact]
    public async Task Un_404_de_ruta_inexistente_no_provoca_reenvios_que_dupliquen()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
        for (int i = 0; i < 20; i++) api.RespuestasGet.Enqueue(() => throw Rechazo(HttpStatusCode.NotFound, "Recurso no encontrado."));

        await Assert.ThrowsAsync<ResultadoDesconocidoException>(
            () => Crear(api, esperaMaxSegundos: 9).EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));

        Assert.Single(api.Posts); // un backend sin el endpoint nunca recibe un segundo POST
    }

    // ── 5. Rechazos definitivos del servidor (409 / 422 / 403 / 401) ─────────────────────────────

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "Billete 500651: estatus actual 'vendido'. No disponible para venta")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "Items de venta son requeridos")]
    [InlineData(HttpStatusCode.Forbidden, "La venta contiene billetes que no pertenecen al billetero de la sesion")]
    [InlineData(HttpStatusCode.Unauthorized, "Sesión expirada")]
    [InlineData(HttpStatusCode.BadRequest, "Solicitud inválida")]
    public async Task Rechazo_definitivo_se_propaga_con_el_mensaje_del_backend_sin_consultar(HttpStatusCode codigo, string mensaje)
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw Rechazo(codigo, mensaje));
        var ejecutor = Crear(api);

        var ex = await Assert.ThrowsAsync<ApiException>(
            () => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));

        Assert.Equal(codigo, ex.StatusCode);
        Assert.Equal(mensaje, ex.Message);
        Assert.Single(api.Posts);
        Assert.Empty(api.Gets);                       // el servidor ya respondió: no hay nada que consultar
        Assert.Equal(0, ejecutor.PendientesCount);    // la intención quedó resuelta
    }

    [Fact]
    public async Task Tras_un_rechazo_definitivo_el_siguiente_intento_es_una_operacion_nueva()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw Rechazo(HttpStatusCode.Conflict, "estatus actual 'vendido'"));
        var ejecutor = Crear(api);
        await Assert.ThrowsAsync<ApiException>(() => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));

        api.RespuestasPost.Enqueue(() => Venta(3));
        await ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.NotEqual(api.Posts[0].Clave, api.Posts[1].Clave);
    }

    [Fact]
    public async Task Un_409_aun_en_proceso_es_desconocido_y_no_un_rechazo()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw Rechazo(HttpStatusCode.Conflict, "La operacion con esta Idempotency-Key aun se esta procesando; consulte su resultado en un momento."));
        api.RespuestasGet.Enqueue(() => Op("en_proceso"));
        api.RespuestasGet.Enqueue(() => Op("completada", Venta(15)));

        VentaCreadaApi r = await Crear(api).EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta);

        Assert.Equal(15, r.IdVenta);
        Assert.Single(api.Posts);
    }

    [Fact]
    public async Task Operacion_fallida_en_el_servidor_es_un_rechazo_definitivo_con_su_mensaje()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("corte"));
        api.RespuestasGet.Enqueue(() => Op("fallida", error: "Billete 90000: estatus actual 'vendido'."));
        var ejecutor = Crear(api);

        var ex = await Assert.ThrowsAsync<ApiException>(
            () => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));

        Assert.Contains("vendido", ex.Message);
        Assert.Equal(0, ejecutor.PendientesCount);
    }

    [Fact]
    public async Task Sesion_expirada_al_confirmar_conserva_la_clave()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("corte"));
        api.RespuestasGet.Enqueue(() => throw Rechazo(HttpStatusCode.Unauthorized, "Token invalido, expirado o revocado"));
        var ejecutor = Crear(api);

        await Assert.ThrowsAsync<ResultadoDesconocidoException>(
            () => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta));

        Assert.Equal(1, ejecutor.PendientesCount);
    }

    // ── 6. Cancelación del usuario y duplicados simultáneos ──────────────────────────────────────

    [Fact]
    public async Task Cancelacion_del_usuario_se_propaga_y_conserva_la_clave()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("corte"));
        api.RespuestasGet.Enqueue(() => Op("en_proceso"));
        using var cts = new CancellationTokenSource();
        long ahora = 0;
        var ejecutor = new EjecutorIdempotente(api, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(3),
            (_, ct) => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }, () => ahora);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta, null, cts.Token));

        Assert.Equal(1, ejecutor.PendientesCount); // la operación pudo guardarse: se conserva la clave
    }

    [Fact]
    public async Task Doble_envio_simultaneo_de_la_misma_operacion_usa_una_sola_clave_y_el_servidor_crea_una_vez()
    {
        // "Servidor" idempotente mínimo: crea una venta por clave y devuelve la original en un reintento.
        var creadas = new Dictionary<string, VentaCreadaApi>();
        var api = new ApiFalsaIdempotente(creadas);
        var ejecutor = new EjecutorIdempotente(api, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(1), Task.Delay, () => Environment.TickCount64);

        var resultados = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", RutaCrear, PayloadVenta))));

        Assert.Single(creadas);                                   // UNA sola venta creada
        Assert.All(resultados, r => Assert.Equal(creadas.Values.Single().IdVenta, r.IdVenta));
    }

    private sealed class ApiFalsaIdempotente : IApiClient
    {
        private readonly Dictionary<string, VentaCreadaApi> _creadas;
        public ApiFalsaIdempotente(Dictionary<string, VentaCreadaApi> creadas) => _creadas = creadas;

        public Task<T?> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async Task<T?> PostAsync<T>(string path, object? body, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default)
        {
            await Task.Delay(200, cancellationToken); // el servidor tarda: las llamadas del usuario se solapan
            string clave = headers![Constants.IdempotencyKeyHeader];
            lock (_creadas)
            {
                if (!_creadas.TryGetValue(clave, out var venta))
                {
                    venta = new VentaCreadaApi { IdVenta = _creadas.Count + 1, Folio = "V-1", Total = 10m };
                    _creadas[clave] = venta;
                }

                return (T?)(object?)venta;
            }
        }

        public Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> PutAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    // ── 7. ApiClient: la cabecera viaja y no contamina otras peticiones ──────────────────────────

    private sealed class ManejadorFalso : HttpMessageHandler
    {
        public List<HttpRequestMessage> Peticiones { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Peticiones.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"success\":true,\"data\":{\"id_venta\":1,\"folio\":\"V-1\",\"total\":10}}", System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class Token : IAuthTokenProvider
    {
        public Task<string?> GetTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("token-de-prueba");
    }

    [Fact]
    public async Task ApiClient_envia_Idempotency_Key_junto_con_la_autenticacion_actual()
    {
        var manejador = new ManejadorFalso();
        var cliente = new ApiClient(new HttpClient(manejador) { BaseAddress = new Uri("http://localhost/") }, new Token());

        await cliente.PostAsync<VentaCreadaApi>("api/mobile/ventas/crear", PayloadVenta,
            new Dictionary<string, string> { [Constants.IdempotencyKeyHeader] = "clave-1234-uuid" });
        await cliente.PostAsync<VentaCreadaApi>("api/mobile/ventas/crear", PayloadVenta);

        var conClave = manejador.Peticiones[0];
        Assert.Equal("clave-1234-uuid", conClave.Headers.GetValues("Idempotency-Key").Single());
        Assert.Equal("Bearer", conClave.Headers.Authorization!.Scheme);
        Assert.Equal("token-de-prueba", conClave.Headers.Authorization.Parameter);
        Assert.False(manejador.Peticiones[1].Headers.Contains("Idempotency-Key")); // sin clave, nada cambia
    }

    [Fact]
    public void Clasificacion_de_errores_define_que_es_definitivo_y_que_es_desconocido()
    {
        Assert.True(EjecutorIdempotente.EsRechazoDefinitivo(Rechazo(HttpStatusCode.Conflict, "estatus actual 'vendido'")));
        Assert.True(EjecutorIdempotente.EsRechazoDefinitivo(Rechazo(HttpStatusCode.UnprocessableEntity, "x")));
        Assert.False(EjecutorIdempotente.EsRechazoDefinitivo(Rechazo(HttpStatusCode.Conflict, "aun se esta procesando")));
        Assert.False(EjecutorIdempotente.EsRechazoDefinitivo(Rechazo(HttpStatusCode.InternalServerError, "x")));
        Assert.False(EjecutorIdempotente.EsRechazoDefinitivo(Rechazo(HttpStatusCode.RequestTimeout, "x")));
        Assert.False(EjecutorIdempotente.EsRechazoDefinitivo(Rechazo(HttpStatusCode.OK, "respuesta no válida")));

        Assert.True(EjecutorIdempotente.EsFalloDeRed(new HttpRequestException(), CancellationToken.None));
        Assert.True(EjecutorIdempotente.EsFalloDeRed(new TaskCanceledException(), CancellationToken.None)); // timeout de HttpClient
        using var cancelado = new CancellationTokenSource();
        cancelado.Cancel();
        Assert.False(EjecutorIdempotente.EsFalloDeRed(new TaskCanceledException(), cancelado.Token));      // cancelación del usuario
    }
}
