using System.Net;
using System.Text;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Helpers;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>Dirección del servidor configurable desde la app (demo USB / instalaciones locales).</summary>
public class ServidorUrlTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8080/micachito-api/web/", "http://127.0.0.1:8080/micachito-api/web/")]
    [InlineData("http://127.0.0.1:8080/micachito-api/web", "http://127.0.0.1:8080/micachito-api/web/")]
    [InlineData("127.0.0.1:8080/micachito-api/web", "http://127.0.0.1:8080/micachito-api/web/")]
    [InlineData("  http://192.168.1.93/micachito-api/web/  ", "http://192.168.1.93/micachito-api/web/")]
    [InlineData("http://10.0.2.2:8080", "http://10.0.2.2:8080/")]
    [InlineData("https://servidor.ejemplo.mx/api", "https://servidor.ejemplo.mx/api/")]
    public void Normaliza_agregando_esquema_y_barra_final(string entrada, string esperado)
    {
        Assert.True(ServidorUrl.TryNormalizar(entrada, out var url, out var error));
        Assert.Equal(esperado, url);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://servidor/")]
    [InlineData("http://")]
    [InlineData("http://usuario:clave@servidor/")]
    [InlineData("http://servidor/api?x=1")]
    [InlineData("http://servidor/api#frag")]
    [InlineData("http://mi servidor/")]
    public void Rechaza_direcciones_invalidas_con_mensaje(string? entrada)
    {
        Assert.False(ServidorUrl.TryNormalizar(entrada, out var url, out var error));
        Assert.Equal(string.Empty, url);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Url_normalizada_conserva_el_prefijo_al_combinar_rutas_relativas_como_ApiClient()
    {
        ServidorUrl.TryNormalizar("127.0.0.1:8080/micachito-api/web", out var url, out _);
        var combinada = new Uri(new Uri(url), "api/mobile/auth/login");
        Assert.Equal("http://127.0.0.1:8080/micachito-api/web/api/mobile/auth/login", combinada.ToString());
    }
}

public class ServidorActualHandlerTests
{
    private sealed class Captura : HttpMessageHandler
    {
        public Uri? Recibida;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Recibida = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static (HttpClient cliente, Captura captura) Crear(Func<string> baseActual)
    {
        var captura = new Captura();
        var handler = new ServidorActualHandler(baseActual) { InnerHandler = captura };
        return (new HttpClient(handler) { BaseAddress = ServidorActualHandler.BaseMarcador }, captura);
    }

    [Fact]
    public async Task Reescribe_la_peticion_hacia_la_url_vigente_con_prefijo_y_query()
    {
        var (cliente, captura) = Crear(() => "http://127.0.0.1:8080/micachito-api/web/");
        await cliente.GetAsync("api/mobile/ventas?pagina=2&x=a%20b");
        Assert.Equal("http://127.0.0.1:8080/micachito-api/web/api/mobile/ventas?pagina=2&x=a%20b",
            captura.Recibida!.AbsoluteUri);
    }

    [Fact]
    public async Task Un_cambio_de_servidor_aplica_al_mismo_HttpClient_sin_recrearlo()
    {
        var actual = "http://10.0.2.2:8080/";
        var (cliente, captura) = Crear(() => actual);

        await cliente.GetAsync("api/mobile/auth/verify");
        Assert.Equal("http://10.0.2.2:8080/api/mobile/auth/verify", captura.Recibida!.AbsoluteUri);

        actual = "http://192.168.1.93/micachito-api/web/";
        await cliente.GetAsync("api/mobile/auth/verify");
        Assert.Equal("http://192.168.1.93/micachito-api/web/api/mobile/auth/verify", captura.Recibida!.AbsoluteUri);
    }

    [Fact]
    public async Task No_toca_peticiones_que_ya_traen_otro_host()
    {
        var (cliente, captura) = Crear(() => "http://127.0.0.1:8080/");
        await cliente.GetAsync("http://otro.host/ruta");
        Assert.Equal("http://otro.host/ruta", captura.Recibida!.AbsoluteUri);
    }
}

public class ServidorConexionProbeTests
{
    private sealed class Falso(Func<HttpRequestMessage, Task<HttpResponseMessage>> f) : HttpMessageHandler
    {
        public HttpRequestMessage? Peticion;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Peticion = request;
            return f(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode codigo) => new(codigo)
    {
        Content = new StringContent("{\"success\":false}", Encoding.UTF8, "application/json")
    };

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.OK)]
    public async Task Json_401_o_200_es_un_servidor_Mi_Cachito(HttpStatusCode codigo)
    {
        var falso = new Falso(_ => Task.FromResult(Json(codigo)));
        var r = await ServidorConexionProbe.ProbarAsync(new HttpClient(falso), "http://h:8080/micachito-api/web/");

        Assert.True(r.EsCorrecto);
        Assert.Equal((int)codigo, r.CodigoHttp);
        // Solo lectura: GET anonimo a auth/verify, sin Authorization.
        Assert.Equal(HttpMethod.Get, falso.Peticion!.Method);
        Assert.Equal("http://h:8080/micachito-api/web/api/mobile/auth/verify", falso.Peticion.RequestUri!.ToString());
        Assert.Null(falso.Peticion.Headers.Authorization);
    }

    [Fact]
    public async Task Respuesta_404_indica_ruta_incorrecta()
    {
        var falso = new Falso(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        var r = await ServidorConexionProbe.ProbarAsync(new HttpClient(falso), "http://h/");
        Assert.Equal(EstadoConexionServidor.RutaNoEncontrada, r.Estado);
    }

    [Fact]
    public async Task Respuesta_html_no_es_Mi_Cachito()
    {
        var falso = new Falso(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("<html/>", Encoding.UTF8, "text/html")
        }));
        var r = await ServidorConexionProbe.ProbarAsync(new HttpClient(falso), "http://h/");
        Assert.Equal(EstadoConexionServidor.NoEsMiCachito, r.Estado);
    }

    [Fact]
    public async Task Error_500_se_reporta_como_error_del_servidor()
    {
        var falso = new Falso(_ => Task.FromResult(Json(HttpStatusCode.InternalServerError)));
        var r = await ServidorConexionProbe.ProbarAsync(new HttpClient(falso), "http://h/");
        Assert.Equal(EstadoConexionServidor.ErrorDelServidor, r.Estado);
    }

    [Fact]
    public async Task Sin_conexion_se_reporta_con_mensaje_claro()
    {
        var falso = new Falso(_ => throw new HttpRequestException("refused"));
        var r = await ServidorConexionProbe.ProbarAsync(new HttpClient(falso), "http://h/");
        Assert.Equal(EstadoConexionServidor.SinConexion, r.Estado);
        Assert.Null(r.CodigoHttp);
    }

    [Fact]
    public async Task Cancelacion_del_usuario_no_se_disfraza_de_tiempo_agotado()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var falso = new Falso(_ => throw new OperationCanceledException(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ServidorConexionProbe.ProbarAsync(new HttpClient(falso), "http://h/", cts.Token));
    }
}
