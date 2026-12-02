using System.Net;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Responses;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// E6.9: Tiempo Aire contra el backend (TAECEL). Pruebas SIMULADAS (sin red, sin recargas reales) del servicio puro:
/// catálogo, referencia de idempotencia por intención, seguimiento del estado, recuperación y errores.
/// </summary>
public class TiempoAireServiceTests
{
    private const string Codigo = "RE_MOVISTAR";
    private const string Telefono = "2227861284";
    private const string RutaRecargas = "api/mobile/tiempo-aire/recargas";

    // ── Doble de IApiClient: un "backend" con respuestas guionadas ──────────────────────────────

    private sealed class ApiFalsa : IApiClient
    {
        public List<(string Ruta, object? Cuerpo)> Posts { get; } = new();
        public List<string> Gets { get; } = new();
        public Queue<Func<object?>> RespuestasPost { get; } = new();
        public Queue<Func<object?>> RespuestasGet { get; } = new();

        /// <summary>Si se asigna, el POST de recargas espera a que se libere (para simular dos toques simultáneos).</summary>
        public TaskCompletionSource<bool>? CompuertaPost { get; set; }

        public async Task<T?> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Posts.Add((path, body));
            if (CompuertaPost is not null)
            {
                await CompuertaPost.Task;
            }

            return (T?)RespuestasPost.Dequeue()();
        }

        public Task<T?> PostAsync<T>(string path, object? body, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Las recargas usan la referencia del cuerpo, no cabeceras.");

        public Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Gets.Add(path);
            return Task.FromResult((T?)RespuestasGet.Dequeue()());
        }

        public Task<T?> PutAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class Reloj
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        public List<TimeSpan> Esperas { get; } = new();
    }

    private static (TiempoAireService Servicio, Reloj Reloj) Crear(
        ApiFalsa api,
        int esperaMaxSegundos = 120,
        int vigenciaMinutos = 15,
        Func<string?>? alcance = null)
    {
        var reloj = new Reloj();
        int n = 0;
        var servicio = new TiempoAireService(
            api,
            TimeSpan.FromSeconds(4),
            TimeSpan.FromSeconds(esperaMaxSegundos),
            TimeSpan.FromMinutes(vigenciaMinutos),
            (espera, _) => { reloj.Esperas.Add(espera); reloj.Ahora += espera; return Task.CompletedTask; },
            () => reloj.Ahora,
            () => $"ref-{++n}",
            alcance);
        return (servicio, reloj);
    }

    private static RecargaApi Op(string estado, bool final, long id = 7951, string? creacion = null, string? folio = null, string? mensaje = null)
        => new()
        {
            IdTransaccion = id,
            Estado = estado,
            EstadoFinal = final,
            Mensaje = mensaje ?? $"mensaje de {estado}",
            Monto = 10m,
            Destino = "******1284",
            CodigoProveedor = Codigo,
            Folio = folio,
            Creacion = creacion,
        };

    private static ApiException Rechazo(int http, string mensaje) => new((HttpStatusCode)http, mensaje);

    private static string RefDelPost(ApiFalsa api, int indice) => ((SolicitudRecargaApi)api.Posts[indice].Cuerpo!).ReferenciaIdempotencia;

    // ── Catálogo ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Catalogo_SeObtieneDelBackend_FiltraInutilizablesYSeConserva()
    {
        var api = new ApiFalsa();
        api.RespuestasGet.Enqueue(() => new List<ProveedorTiempoAireApi>
        {
            new() { IdProveedor = 6, IdApp = 6, NombreProveedor = "Movistar", CodigoProveedor = Codigo, Montos = new() { 50m, 10m, 10m, 0m, 20m } },
            new() { IdProveedor = 9, IdApp = 9, NombreProveedor = "Sin codigo", CodigoProveedor = " ", Montos = new() { 10m } },
            new() { IdProveedor = 10, IdApp = 10, NombreProveedor = "Sin montos", CodigoProveedor = "X", Montos = new() },
        });
        var (svc, _) = Crear(api);

        var lista = await svc.ObtenerProveedoresAsync();
        var segunda = await svc.ObtenerProveedoresAsync();

        Assert.Single(lista);
        Assert.Equal(new[] { 10m, 20m, 50m }, lista[0].Montos);
        Assert.Same(lista, segunda);
        Assert.Equal(new[] { "api/mobile/tiempo-aire/proveedores" }, api.Gets.ToArray());
        Assert.Equal(Codigo, svc.ObtenerProveedorCargado(6)!.CodigoProveedor);
        Assert.Null(svc.ObtenerProveedorCargado(999));
    }

    [Fact]
    public async Task Catalogo_SoloSeOfrecenLosMontosQueElBackendMarcaComoVendibles()
    {
        var api = new ApiFalsa();
        api.RespuestasGet.Enqueue(() => new List<ProveedorTiempoAireApi>
        {
            // 10 y 50 vendibles; 20 y 30 no; 70 viene como vendible pero no está en el catálogo local: no se inventa
            new() { IdApp = 6, CodigoProveedor = Codigo, Montos = new() { 10m, 20m, 30m, 50m }, MontosVendibles = new() { 50m, 10m, 70m } },
            // sin ningún monto vendible: el proveedor no se ofrece
            new() { IdApp = 7, CodigoProveedor = "X", Montos = new() { 10m, 20m }, MontosVendibles = new() },
            // el backend no informó montos_vendibles (versión anterior): se conserva el catálogo positivo
            new() { IdApp = 8, CodigoProveedor = "Y", Montos = new() { 0m, 15m, 25m }, MontosVendibles = null },
        });
        var (svc, _) = Crear(api);

        var lista = await svc.ObtenerProveedoresAsync();

        Assert.Equal(new[] { 6, 8 }, lista.Select(p => p.IdApp).ToArray());
        Assert.Equal(new[] { 10m, 50m }, lista[0].Montos);
        Assert.Equal(new[] { 15m, 25m }, lista[1].Montos);
    }

    [Fact]
    public async Task Catalogo_Forzar_VuelveAConsultar()
    {
        var api = new ApiFalsa();
        api.RespuestasGet.Enqueue(() => new List<ProveedorTiempoAireApi> { new() { IdApp = 1, CodigoProveedor = "A", Montos = new() { 10m } } });
        api.RespuestasGet.Enqueue(() => new List<ProveedorTiempoAireApi> { new() { IdApp = 2, CodigoProveedor = "B", Montos = new() { 20m } } });
        var (svc, _) = Crear(api);

        await svc.ObtenerProveedoresAsync();
        var nueva = await svc.ObtenerProveedoresAsync(forzar: true);

        Assert.Equal(2, api.Gets.Count);
        Assert.Equal("B", nueva[0].CodigoProveedor);
    }

    [Fact]
    public async Task Catalogo_ConErrorDeRed_NoInventaCatalogoYSePuedeReintentar()
    {
        var api = new ApiFalsa();
        api.RespuestasGet.Enqueue(() => throw new HttpRequestException("sin red"));
        api.RespuestasGet.Enqueue(() => new List<ProveedorTiempoAireApi> { new() { IdApp = 1, CodigoProveedor = "A", Montos = new() { 10m } } });
        var (svc, _) = Crear(api);

        await Assert.ThrowsAsync<HttpRequestException>(() => svc.ObtenerProveedoresAsync());
        Assert.Null(svc.ObtenerProveedorCargado(1));
        var lista = await svc.ObtenerProveedoresAsync();
        Assert.Single(lista);
    }

    // ── Teléfono y estados ─────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("2227861284", null)]
    [InlineData("5512345678", null)]
    [InlineData("222786128", "El número debe tener 10 dígitos.")]
    [InlineData("22278612845", "El número debe tener 10 dígitos.")]
    [InlineData("22278612a4", "El número debe tener 10 dígitos.")]
    [InlineData("0227861284", "El número no puede empezar con 0.")]
    [InlineData("1111111111", "Ingresa un número de teléfono real.")]
    [InlineData("", "El número debe tener 10 dígitos.")]
    public void Telefono_Validacion(string numero, string? esperado)
        => Assert.Equal(esperado, TiempoAireTelefono.Error(numero));

    [Theory]
    [InlineData("exitosa", true, ResultadoRecarga.Exitosa)]
    [InlineData("conciliada_exitosa", true, ResultadoRecarga.Exitosa)]
    [InlineData("fallida", true, ResultadoRecarga.NoCompletada)]
    [InlineData("conciliada_fallida", true, ResultadoRecarga.NoCompletada)]
    [InlineData("rechazada", true, ResultadoRecarga.NoCompletada)]
    [InlineData("no_enviada", true, ResultadoRecarga.NoCompletada)]
    [InlineData("reembolsada", true, ResultadoRecarga.Reembolsada)]
    [InlineData("incierta", false, ResultadoRecarga.Verificando)]
    [InlineData("reservada", false, ResultadoRecarga.Procesando)]
    [InlineData("enviando", false, ResultadoRecarga.Procesando)]
    [InlineData("solicitada", false, ResultadoRecarga.Procesando)]
    [InlineData("pendiente", false, ResultadoRecarga.Procesando)]
    [InlineData("estado_nuevo", false, ResultadoRecarga.Procesando)]
    [InlineData("estado_nuevo", true, ResultadoRecarga.Desconocido)]
    public void Estados_SeClasificanSinInventarExito(string estado, bool final, ResultadoRecarga esperado)
        => Assert.Equal(esperado, EstadosRecarga.Clasificar(estado, final));

    // ── Recarga: flujo normal ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Recarga_EnviaLosCamposExactosYSigueHastaElEstadoFinal_SinMostrarExitoAntes()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => Op("solicitada", false, creacion: "creada"));
        api.RespuestasGet.Enqueue(() => Op("pendiente", false));
        api.RespuestasGet.Enqueue(() => Op("exitosa", true, folio: "587000"));
        var (svc, reloj) = Crear(api);
        var vistos = new List<string>();

        var r = await svc.RecargarAsync(Codigo, 10m, "222-786-1284", new Sincrono<RecargaApi>(x => vistos.Add(x.Estado)));

        // cuerpo exacto: solo los 4 campos del contrato, teléfono solo dígitos
        var cuerpo = Assert.IsType<SolicitudRecargaApi>(api.Posts.Single().Cuerpo);
        Assert.Equal(RutaRecargas, api.Posts.Single().Ruta);
        Assert.Equal((Codigo, 10m, Telefono, "ref-1"), (cuerpo.CodigoProveedor, cuerpo.Monto, cuerpo.Telefono, cuerpo.ReferenciaIdempotencia));
        // seguimiento cada 4 s (dentro de 3–5 s) por el id devuelto
        Assert.Equal(new[] { TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4) }, reloj.Esperas.ToArray());
        Assert.Equal(new[] { "api/mobile/tiempo-aire/recargas/7951", "api/mobile/tiempo-aire/recargas/7951" }, api.Gets.ToArray());
        // el éxito solo aparece cuando el backend lo confirma
        Assert.Equal(new[] { "solicitada", "pendiente", "exitosa" }, vistos.ToArray());
        Assert.Equal(ResultadoRecarga.Exitosa, r.Estado);
        Assert.True(r.EsFinal);
        Assert.Equal("587000", r.Recarga.Folio);
        Assert.False(r.EraOperacionAnterior);
        Assert.Equal(0, svc.ReferenciasPendientes); // al llegar a un estado final la referencia se descarta
    }

    [Theory]
    [InlineData("rechazada", ResultadoRecarga.NoCompletada)]
    [InlineData("fallida", ResultadoRecarga.NoCompletada)]
    [InlineData("reembolsada", ResultadoRecarga.Reembolsada)]
    public async Task Recarga_EstadosFinalesNoExitosos_NuncaSePresentanComoExito(string estado, ResultadoRecarga esperado)
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => Op(estado, true, creacion: "creada"));
        var (svc, _) = Crear(api);

        var r = await svc.RecargarAsync(Codigo, 10m, Telefono);

        Assert.Equal(esperado, r.Estado);
        Assert.NotEqual(ResultadoRecarga.Exitosa, r.Estado);
        Assert.Empty(api.Gets); // ya era final: no hay seguimiento
        Assert.Equal(0, svc.ReferenciasPendientes);
    }

    [Theory]
    [InlineData("", 10, "2227861284")]
    [InlineData(Codigo, 0, "2227861284")]
    [InlineData(Codigo, 10, "222786128")]
    public async Task Recarga_DatosIncompletos_NoLlamaAlBackend(string codigo, int monto, string telefono)
    {
        var api = new ApiFalsa();
        var (svc, _) = Crear(api);

        await Assert.ThrowsAsync<ArgumentException>(() => svc.RecargarAsync(codigo, monto, telefono));
        Assert.Empty(api.Posts);
    }

    // ── Idempotencia y errores ─────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(FallosDeTransporte))]
    public async Task Idempotencia_UnFalloDeRedOServidorConservaLaReferenciaYElReintentoLaReutiliza(Func<Exception> fallo)
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw fallo());
        api.RespuestasPost.Enqueue(() => Op("solicitada", false, creacion: "existente")); // el backend ya la había registrado
        api.RespuestasGet.Enqueue(() => Op("exitosa", true));
        var (svc, _) = Crear(api);

        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));
        Assert.Equal("ref-1", svc.ReferenciaPendiente(Codigo, 10m, Telefono));
        var r = await svc.RecargarAsync(Codigo, 10m, Telefono);

        Assert.Equal(2, api.Posts.Count);
        Assert.Equal(RefDelPost(api, 0), RefDelPost(api, 1)); // MISMA referencia: no se duplica
        Assert.Equal(ResultadoRecarga.Exitosa, r.Estado);
        Assert.Equal(0, svc.ReferenciasPendientes);
    }

    public static IEnumerable<object[]> FallosDeTransporte()
    {
        yield return new object[] { (Func<Exception>)(() => new HttpRequestException("sin conexión")) };
        yield return new object[] { (Func<Exception>)(() => new TaskCanceledException("timeout")) };
        yield return new object[] { (Func<Exception>)(() => new ApiException(HttpStatusCode.ServiceUnavailable, "no disponible")) };
        yield return new object[] { (Func<Exception>)(() => new ApiException(HttpStatusCode.BadGateway, "respuesta no válida")) };
        yield return new object[] { (Func<Exception>)(() => new ApiException(HttpStatusCode.RequestTimeout, "timeout")) };
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, "Este producto o monto no esta disponible por el momento.")]
    [InlineData(HttpStatusCode.Conflict, "Ya hay una recarga en proceso para ese numero y monto.")]
    [InlineData(HttpStatusCode.Forbidden, "Tu billetero no tiene el permiso de venta de Tiempo Aire")]
    [InlineData(HttpStatusCode.Unauthorized, "Sesión inválida")]
    [InlineData(HttpStatusCode.BadRequest, "Falta codigo_proveedor, telefono o referencia_idempotencia")]
    public async Task Idempotencia_UnRechazoDefinitivoDelBackendMuestraSuMensajeYDescartaLaReferencia(HttpStatusCode http, string mensaje)
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw Rechazo((int)http, mensaje));
        api.RespuestasPost.Enqueue(() => Op("solicitada", false, creacion: "creada"));
        api.RespuestasGet.Enqueue(() => Op("exitosa", true));
        var (svc, _) = Crear(api);

        var ex = await Assert.ThrowsAsync<ApiException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));
        Assert.Equal(mensaje, ex.ServerMessage);
        Assert.Equal(0, svc.ReferenciasPendientes);

        // una compra nueva con los mismos datos es una intención nueva: otra referencia
        await svc.RecargarAsync(Codigo, 10m, Telefono);
        Assert.NotEqual(RefDelPost(api, 0), RefDelPost(api, 1));
    }

    [Fact]
    public async Task Idempotencia_DobleToqueSimultaneo_EnviaUnaSolaSolicitud()
    {
        var api = new ApiFalsa { CompuertaPost = new TaskCompletionSource<bool>() };
        api.RespuestasPost.Enqueue(() => Op("exitosa", true, creacion: "creada"));
        var (svc, _) = Crear(api);

        var primera = svc.RecargarAsync(Codigo, 10m, Telefono);
        var segunda = svc.RecargarAsync(Codigo, 10m, Telefono);
        api.CompuertaPost.SetResult(true);
        var r1 = await primera;
        var r2 = await segunda;

        Assert.Single(api.Posts);
        Assert.Same(r1, r2);
    }

    [Fact]
    public async Task Idempotencia_IntencionesDistintasUsanReferenciasDistintas()
    {
        var api = new ApiFalsa();
        for (int i = 0; i < 3; i++)
        {
            api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
        }

        var (svc, _) = Crear(api);
        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));
        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 20m, Telefono));
        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, "5512345678"));

        Assert.Equal(3, api.Posts.Select((_, i) => RefDelPost(api, i)).Distinct().Count());
        Assert.Equal(3, svc.ReferenciasPendientes);
    }

    [Fact]
    public async Task Idempotencia_LaReferenciaPendienteNoSeComparteEntreBilleteros()
    {
        string? billetero = "1";
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
        var (svc, _) = Crear(api, alcance: () => billetero);

        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));
        billetero = "2";
        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));

        Assert.NotEqual(RefDelPost(api, 0), RefDelPost(api, 1));
    }

    [Fact]
    public async Task Idempotencia_UnaReferenciaPendienteCaducaYSeUsaOtra()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
        api.RespuestasPost.Enqueue(() => throw new HttpRequestException("sin red"));
        var (svc, reloj) = Crear(api, vigenciaMinutos: 15);

        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));
        reloj.Ahora += TimeSpan.FromMinutes(16);
        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));

        Assert.NotEqual(RefDelPost(api, 0), RefDelPost(api, 1));
    }

    [Fact]
    public async Task Idempotencia_UnaOperacionAnteriorYaFinalSeInformaComoTal()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new TaskCanceledException("timeout"));
        // el backend ya la tenía y ya terminó: devuelve la operación existente en estado final
        api.RespuestasPost.Enqueue(() => Op("exitosa", true, creacion: "existente"));
        var (svc, _) = Crear(api);

        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync(Codigo, 10m, Telefono));
        var r = await svc.RecargarAsync(Codigo, 10m, Telefono);

        Assert.True(r.EraOperacionAnterior);
        Assert.Equal(ResultadoRecarga.Exitosa, r.Estado);
        Assert.Equal(0, svc.ReferenciasPendientes);
    }

    // ── Seguimiento, incierta y recuperación ───────────────────────────────────────────────────

    [Fact]
    public async Task Seguimiento_UnaConsultaPerdidaNoCambiaNadaYSeReintenta()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => Op("solicitada", false, creacion: "creada"));
        api.RespuestasGet.Enqueue(() => throw new HttpRequestException("sin red"));
        api.RespuestasGet.Enqueue(() => throw new ApiException(HttpStatusCode.ServiceUnavailable, "no disponible"));
        api.RespuestasGet.Enqueue(() => Op("exitosa", true));
        var (svc, _) = Crear(api);

        var r = await svc.RecargarAsync(Codigo, 10m, Telefono);

        Assert.Single(api.Posts); // jamás se vuelve a solicitar
        Assert.Equal(3, api.Gets.Count);
        Assert.Equal(ResultadoRecarga.Exitosa, r.Estado);
    }

    [Fact]
    public async Task Seguimiento_AgotadaLaEsperaQuedaProcesandoYLaReferenciaSeConserva()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => Op("solicitada", false, creacion: "creada"));
        for (int i = 0; i < 10; i++)
        {
            api.RespuestasGet.Enqueue(() => Op("pendiente", false));
        }

        var (svc, reloj) = Crear(api, esperaMaxSegundos: 20);

        var r = await svc.RecargarAsync(Codigo, 10m, Telefono);

        Assert.Equal(ResultadoRecarga.Procesando, r.Estado);
        Assert.False(r.EsFinal);
        Assert.Equal(5, api.Gets.Count); // 20 s / 4 s
        Assert.Equal(TimeSpan.FromSeconds(20), reloj.Esperas.Aggregate(TimeSpan.Zero, (a, b) => a + b));
        Assert.Equal("ref-1", svc.ReferenciaPendiente(Codigo, 10m, Telefono));
    }

    [Fact]
    public async Task Incierta_DejaDeConsultarYOfreceRecuperar()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => Op("solicitada", false, creacion: "creada"));
        api.RespuestasGet.Enqueue(() => Op("incierta", false));
        var (svc, _) = Crear(api);

        var r = await svc.RecargarAsync(Codigo, 10m, Telefono);

        Assert.Equal(ResultadoRecarga.Verificando, r.Estado);
        Assert.True(r.PuedeRecuperar);
        Assert.False(r.EsFinal);
        Assert.Single(api.Gets);
        Assert.Equal(1, svc.ReferenciasPendientes); // no es final: la referencia se conserva
    }

    [Theory]
    [InlineData("exitosa", false)]
    [InlineData("pendiente", false)]
    [InlineData("rechazada", false)]
    [InlineData("incierta", true)]
    public void Recuperar_SoloSeOfreceCuandoElEstadoEsIncierta(string estado, bool esperado)
        => Assert.Equal(esperado, new ResultadoRecargaApp { Recarga = Op(estado, estado != "incierta" && estado != "pendiente") }.PuedeRecuperar);

    [Fact]
    public async Task Recuperar_PideLaRecuperacionAlBackendYSigueHastaElResultado()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => Op("incierta", false).ConRecuperacion("solicitada"));
        api.RespuestasGet.Enqueue(() => Op("incierta", false));
        api.RespuestasGet.Enqueue(() => Op("conciliada_exitosa", true));
        var (svc, _) = Crear(api);

        var solicitud = await svc.RecuperarAsync(7951);
        var r = await svc.SeguirAsync(solicitud, null, default, seguirSiIncierta: true);

        Assert.Equal("api/mobile/tiempo-aire/recargas/7951/recuperar", api.Posts.Single().Ruta);
        Assert.Null(api.Posts.Single().Cuerpo); // no se reenvía ningún dato de la recarga
        Assert.Equal("solicitada", solicitud.Recuperacion);
        Assert.Equal(ResultadoRecarga.Exitosa, r.Estado); // conciliada_exitosa confirmada por el backend
        Assert.Equal(2, api.Gets.Count);
    }

    [Fact]
    public async Task Recuperar_ConErrorDelBackendLoPropaga_SinCrearNada()
    {
        var api = new ApiFalsa();
        api.RespuestasPost.Enqueue(() => throw new ApiException(HttpStatusCode.NotFound, "No se encontro la recarga."));
        var (svc, _) = Crear(api);

        var ex = await Assert.ThrowsAsync<ApiException>(() => svc.RecuperarAsync(1));
        Assert.Equal("No se encontro la recarga.", ex.ServerMessage);
        Assert.Single(api.Posts);
    }

    // ── Historial ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Historial_ArmaLaConsultaConCursorYFiltro()
    {
        var api = new ApiFalsa();
        api.RespuestasGet.Enqueue(() => new HistorialRecargasApi { Items = { Op("exitosa", true) }, Limite = 20, SiguienteAntesId = 7900 });
        var (svc, _) = Crear(api);

        var h = await svc.ListarAsync(limite: 20, antesId: 8000, estado: "exitosa");

        Assert.Equal("api/mobile/tiempo-aire/recargas?limite=20&antes_id=8000&estado=exitosa", api.Gets.Single());
        Assert.Single(h.Items);
        Assert.Equal(7900, h.SiguienteAntesId);
    }

    [Fact]
    public async Task Historial_SinFiltrosUsaLaRutaBase()
    {
        var api = new ApiFalsa();
        api.RespuestasGet.Enqueue(() => null);
        var (svc, _) = Crear(api);

        var h = await svc.ListarAsync();

        Assert.Equal(RutaRecargas, api.Gets.Single());
        Assert.Empty(h.Items);
    }

    // ── Contrato JSON (nombres exactos del backend) ────────────────────────────────────────────

    [Fact]
    public void Contrato_LaSolicitudSerializaLosCamposDelBackend()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(new SolicitudRecargaApi
        {
            CodigoProveedor = Codigo, Monto = 10m, Telefono = Telefono, ReferenciaIdempotencia = "abc",
        });

        Assert.Equal("{\"codigo_proveedor\":\"RE_MOVISTAR\",\"monto\":10,\"telefono\":\"2227861284\",\"referencia_idempotencia\":\"abc\"}", json);
    }

    [Fact]
    public void Contrato_LaOperacionDelBackendSeLeeConSusNombres()
    {
        const string json = "{\"id_transaccion\":7951,\"estado\":\"exitosa\",\"estado_final\":true,\"mensaje\":\"La recarga se realizo correctamente.\","
            + "\"monto\":10,\"destino\":\"******1284\",\"codigo_proveedor\":\"RE_MOVISTAR\",\"fecha\":\"2026-12-01\",\"hora\":\"15:52:06\","
            + "\"folio\":\"587000\",\"id_venta\":2462,\"creacion\":\"creada\"}";

        var r = System.Text.Json.JsonSerializer.Deserialize<RecargaApi>(json)!;

        Assert.Equal((7951L, "exitosa", true, 10m, "587000", 2462L, "creada"), (r.IdTransaccion, r.Estado, r.EstadoFinal, r.Monto, r.Folio, r.IdVenta, r.Creacion));
        Assert.Equal("******1284", r.Destino);
    }
}

internal static class RecargaApiExtensiones
{
    /// <summary>Marca la respuesta de «recuperar» (data = operación + recuperacion).</summary>
    public static RecargaApi ConRecuperacion(this RecargaApi r, string recuperacion)
    {
        r.Recuperacion = recuperacion;
        return r;
    }
}

/// <summary>Progress&lt;T&gt; entrega en otro hilo y sin orden garantizado; en pruebas se necesita síncrono.</summary>
internal sealed class Sincrono<T> : IProgress<T>
{
    private readonly Action<T> _accion;

    public Sincrono(Action<T> accion) => _accion = accion;

    public void Report(T value) => _accion(value);
}