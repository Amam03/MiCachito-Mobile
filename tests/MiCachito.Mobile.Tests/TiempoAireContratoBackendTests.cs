using System.Net;
using System.Text;
using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Responses;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// E6.9: contrato REAL con el backend, sin red. Los JSON de <c>Fixtures/</c> se generaron con el código real del
/// backend (TaecelMobileApi y el catálogo de Tiempo Aire; operaciones 7951 y 7844 de pruebas, con el teléfono ya
/// enmascarado por el backend) y se pasan por el <see cref="ApiClient"/> verdadero, de modo que se prueban el sobre
/// {success,data,message}, los nombres snake_case y los errores HTTP tal como los verá la app.
/// </summary>
public class TiempoAireContratoBackendTests
{
    private sealed class Token : IAuthTokenProvider
    {
        public Task<string?> GetTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("token-de-prueba");
    }

    private sealed class Servidor : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, (HttpStatusCode, string)> _responder;

        public List<(HttpMethod Metodo, string Ruta, string? Cuerpo)> Peticiones { get; } = new();

        public Servidor(Func<HttpRequestMessage, string?, (HttpStatusCode, string)> responder) => _responder = responder;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? cuerpo = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Peticiones.Add((request.Method, request.RequestUri!.PathAndQuery.TrimStart('/'), cuerpo));
            var (codigo, json) = _responder(request, cuerpo);
            return new HttpResponseMessage(codigo) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static string Fixture(string nombre) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", nombre));

    private static (TiempoAireService Servicio, Servidor Servidor) Crear(Func<HttpRequestMessage, string?, (HttpStatusCode, string)> responder)
    {
        var servidor = new Servidor(responder);
        var api = new ApiClient(new HttpClient(servidor) { BaseAddress = new Uri("http://localhost:8080/") }, new Token());
        return (new TiempoAireService(api), servidor);
    }

    [Fact]
    public async Task Proveedores_ElCatalogoRealSoloOfreceLosMontosQueTaecelPuedeProcesar()
    {
        var (svc, servidor) = Crear((_, _) => (HttpStatusCode.OK, Fixture("tiempo_aire_proveedores.json")));
        // lo que el backend entregó (catálogo local completo + montos_vendibles)
        using var doc = JsonDocument.Parse(Fixture("tiempo_aire_proveedores.json"));
        var crudo = doc.RootElement.GetProperty("data").EnumerateArray().ToList();
        int montosLocales = crudo.Sum(p => p.GetProperty("montos").GetArrayLength());
        int montosVendibles = crudo.Sum(p => p.GetProperty("montos_vendibles").GetArrayLength());
        Assert.Equal((34, 286, 176), (crudo.Count, montosLocales, montosVendibles)); // línea base real: 286 locales, 176 aprobados y vigentes

        var lista = await svc.ObtenerProveedoresAsync();

        Assert.Equal("api/mobile/tiempo-aire/proveedores", servidor.Peticiones.Single().Ruta);
        // lo que se ofrece = exactamente lo vendible, ni un monto más
        Assert.Equal(montosVendibles, lista.Sum(p => p.Montos.Count));
        foreach (var p in lista)
        {
            var backend = crudo.Single(c => c.GetProperty("id_app").GetInt32() == p.IdApp);
            var vendibles = backend.GetProperty("montos_vendibles").EnumerateArray().Select(m => m.GetDecimal()).OrderBy(m => m).ToList();
            Assert.Equal(vendibles, p.Montos);
        }

        // Movistar: 12 de 16 montos locales (entre ellos no está el 0.00 del catálogo ni los no aprobados)
        var movistar = lista.Single(p => p.CodigoProveedor == "RE_MOVISTAR");
        Assert.Equal(6, movistar.IdApp);
        Assert.Equal(new[] { 10m, 20m, 30m, 50m, 60m, 80m, 100m, 120m, 150m, 200m, 300m, 500m }, movistar.Montos);
        // los 11 proveedores sin ningún monto vendible no se ofrecen (no se podría completar ninguna recarga)
        Assert.Equal(34 - 11, lista.Count);
        Assert.DoesNotContain(lista, p => p.Montos.Count == 0);
        Assert.Equal(lista.Count, lista.Select(p => p.IdApp).Distinct().Count()); // id_app único: enlaza con la apariencia local
    }

    [Fact]
    public async Task Proveedores_ConUnBackendQueNoInformaMontosVendibles_SeConservaElCatalogoYLaSolicitudValida()
    {
        // versión anterior del backend: sin `montos_vendibles` (el campo es aditivo)
        var json = JsonDocument.Parse(Fixture("tiempo_aire_proveedores.json")).RootElement.GetProperty("data").EnumerateArray()
            .Select(p => new Dictionary<string, JsonElement>(p.EnumerateObject().Where(x => x.Name != "montos_vendibles").ToDictionary(x => x.Name, x => x.Value.Clone())))
            .ToList();
        var (svc, _) = Crear((_, _) => (HttpStatusCode.OK, JsonSerializer.Serialize(new { success = true, data = json })));

        var lista = await svc.ObtenerProveedoresAsync();

        Assert.Equal(34, lista.Count);
        Assert.All(lista, p => Assert.All(p.Montos, m => Assert.True(m > 0))); // el 0.00 sigue descartándose
        Assert.Contains(0m, JsonDocument.Parse(Fixture("tiempo_aire_proveedores.json")).RootElement.GetProperty("data").EnumerateArray()
            .SelectMany(p => p.GetProperty("montos").EnumerateArray().Select(m => m.GetDecimal())));
    }

    [Fact]
    public async Task Estado_LaOperacionRealExitosaSeLeeCompleta()
    {
        var (svc, servidor) = Crear((_, _) => (HttpStatusCode.OK, Fixture("tiempo_aire_recarga_exitosa.json")));

        var r = await svc.ConsultarAsync(7951);

        Assert.Equal("api/mobile/tiempo-aire/recargas/7951", servidor.Peticiones.Single().Ruta);
        Assert.Equal((7951L, "exitosa", true, 10m, "RE_MOVISTAR", "587000", 2462L), (r.IdTransaccion, r.Estado, r.EstadoFinal, r.Monto, r.CodigoProveedor, r.Folio, r.IdVenta));
        Assert.Equal("******1284", r.Destino);
        Assert.Equal(ResultadoRecarga.Exitosa, new ResultadoRecargaApp { Recarga = r }.Estado);
        Assert.Equal("La recarga se realizo correctamente.", new ResultadoRecargaApp { Recarga = r }.Mensaje);
    }

    [Fact]
    public async Task Historial_ElListadoRealIncluyeLaRechazadaSinFolio()
    {
        var (svc, servidor) = Crear((_, _) => (HttpStatusCode.OK, Fixture("tiempo_aire_historial.json")));

        var h = await svc.ListarAsync(limite: 10);

        Assert.Equal("api/mobile/tiempo-aire/recargas?limite=10", servidor.Peticiones.Single().Ruta);
        Assert.Equal(2, h.Items.Count);
        var rechazada = h.Items.Single(i => i.Estado == "rechazada");
        Assert.Equal(7844L, rechazada.IdTransaccion);
        Assert.Null(rechazada.Folio);
        Assert.Null(rechazada.IdVenta);
        Assert.Equal(ResultadoRecarga.NoCompletada, new ResultadoRecargaApp { Recarga = rechazada }.Estado);
    }

    [Fact]
    public async Task Error404_ElMensajeDelBackendLlegaALaApp()
    {
        var (svc, _) = Crear((_, _) => (HttpStatusCode.NotFound, Fixture("tiempo_aire_no_encontrada.json")));

        var ex = await Assert.ThrowsAsync<ApiException>(() => svc.ConsultarAsync(99999999));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        Assert.Equal("Recarga no encontrada", ex.ServerMessage);
    }

    [Fact]
    public async Task Solicitud_ElCuerpoEsElDelContratoYUnaOperacionExistenteFinalSeReconoce()
    {
        var (svc, servidor) = Crear((req, _) => req.Method == HttpMethod.Post
            ? (HttpStatusCode.OK, Fixture("tiempo_aire_solicitud_existente.json"))
            : (HttpStatusCode.OK, Fixture("tiempo_aire_recarga_exitosa.json")));

        var r = await svc.RecargarAsync("RE_MOVISTAR", 10m, "2227861284");

        var post = servidor.Peticiones.Single();
        Assert.Equal((HttpMethod.Post, "api/mobile/tiempo-aire/recargas"), (post.Metodo, post.Ruta));
        using var doc = JsonDocument.Parse(post.Cuerpo!);
        var campos = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "codigo_proveedor", "monto", "referencia_idempotencia", "telefono" }, campos); // ni id_billetero ni nada más
        Assert.Equal("RE_MOVISTAR", doc.RootElement.GetProperty("codigo_proveedor").GetString());
        Assert.Equal(10m, doc.RootElement.GetProperty("monto").GetDecimal());
        Assert.Equal("2227861284", doc.RootElement.GetProperty("telefono").GetString());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("referencia_idempotencia").GetString()));
        Assert.Equal("existente", r.Recarga.Creacion);
        Assert.True(r.EraOperacionAnterior);
        Assert.Equal(ResultadoRecarga.Exitosa, r.Estado);
    }

    [Fact]
    public async Task Solicitud_ElRechazoPorDuplicadoMuestraTalCualElMotivoDelBackend_SinSeguimientoNiReferenciaPendiente()
    {
        // operación real 8271: TAECEL rechazó la recarga repetida (menos de 10 minutos) y el backend la explica
        var (svc, servidor) = Crear((_, _) => (HttpStatusCode.Created, Fixture("tiempo_aire_recarga_duplicado.json")));

        var r = await svc.RecargarAsync("RE_TELCEL_RECARGA", 10m, "2212736751");

        Assert.Equal(ResultadoRecarga.NoCompletada, r.Estado);
        Assert.True(r.EsFinal);
        Assert.False(r.PuedeRecuperar);
        Assert.Contains("menos de 10 minutos", r.Mensaje);
        Assert.Contains("ningun cargo", r.Mensaje);
        Assert.Equal("Este numero ya recibio una recarga hace menos de 10 minutos. Espera unos minutos para intentarlo de nuevo. No se hizo ningun cargo.", r.Mensaje);
        Assert.Single(servidor.Peticiones);          // estado final: no hay consultas de seguimiento
        Assert.Equal(0, svc.ReferenciasPendientes);  // la referencia se descarta: un intento posterior es una compra nueva
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, "{\"success\":false,\"error\":\"Este producto o monto no esta disponible por el momento.\"}")]
    [InlineData(HttpStatusCode.Conflict, "{\"success\":false,\"error\":\"Ya hay una recarga en proceso para ese numero y monto.\"}")]
    [InlineData(HttpStatusCode.Forbidden, "{\"success\":false,\"error\":\"Tu billetero no tiene el permiso de venta de Tiempo Aire\"}")]
    public async Task Solicitud_LosRechazosDelBackendSeMuestranTalCualYNoQuedaReferencia(HttpStatusCode http, string json)
    {
        var (svc, _) = Crear((_, _) => (http, json));

        var ex = await Assert.ThrowsAsync<ApiException>(() => svc.RecargarAsync("RE_MOVISTAR", 10m, "2227861284"));

        Assert.Equal(http, ex.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(ex.ServerMessage));
        Assert.Equal(0, svc.ReferenciasPendientes);
    }

    [Fact]
    public async Task Solicitud_Un503GenericoDelBackendEsResultadoDesconocidoYConservaLaReferencia()
    {
        var (svc, _) = Crear((_, _) => (HttpStatusCode.ServiceUnavailable, "{\"success\":false,\"error\":\"El servicio de recargas no esta disponible por el momento.\"}"));

        await Assert.ThrowsAsync<RecargaResultadoDesconocidoException>(() => svc.RecargarAsync("RE_MOVISTAR", 10m, "2227861284"));

        Assert.Equal(1, svc.ReferenciasPendientes);
    }
}
