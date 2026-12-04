using MiCachito.Mobile.Helpers;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>Corrección 2: http:// solo para destinos locales/privados; https:// obligatorio para públicos.</summary>
public class ServidorUrlProtocoloTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8080/micachito-api/web/")]   // demostración por USB (adb reverse)
    [InlineData("http://localhost/micachito-api/web/")]
    [InlineData("http://10.0.2.2:8080/")]                       // emulador de Android
    [InlineData("http://10.1.2.3/")]
    [InlineData("http://172.16.0.1/")]
    [InlineData("http://172.31.255.255/")]
    [InlineData("http://192.168.1.93/micachito-api/web/")]
    [InlineData("http://192.168.43.1/")]                        // hotspot de Android
    [InlineData("http://169.254.10.10/")]                       // link-local
    [InlineData("http://laptop-jqnd2mnk/micachito-api/web/")]   // nombre de equipo (una etiqueta)
    [InlineData("http://equipo.local/")]
    [InlineData("http://micachito.test/")]                      // vhost de Laragon
    [InlineData("http://servidor.lan/")]
    [InlineData("http://[::1]:8080/")]
    [InlineData("http://[fd00::1]/")]
    [InlineData("http://[fe80::1]/")]
    public void Http_se_permite_en_destinos_locales_o_privados(string entrada)
    {
        Assert.True(ServidorUrl.TryNormalizar(entrada, out var url, out var error), error);
        Assert.StartsWith("http://", url);
    }

    [Theory]
    [InlineData("http://servidor.ejemplo.mx/")]
    [InlineData("http://micachito.com.mx/api")]
    [InlineData("http://8.8.8.8/")]
    [InlineData("http://172.15.0.1/")]      // justo fuera de 172.16/12
    [InlineData("http://172.32.0.1/")]
    [InlineData("http://192.169.0.1/")]
    [InlineData("http://11.0.0.1/")]
    [InlineData("http://[2001:db8::1]/")]
    public void Http_se_rechaza_en_direcciones_publicas_con_mensaje_claro(string entrada)
    {
        Assert.False(ServidorUrl.TryNormalizar(entrada, out var url, out var error));
        Assert.Equal(string.Empty, url);
        Assert.Equal(ServidorUrl.MensajeHttpsPublico, error);
    }

    [Theory]
    [InlineData("https://servidor.ejemplo.mx/api", "https://servidor.ejemplo.mx/api/")]
    [InlineData("https://8.8.8.8/", "https://8.8.8.8/")]
    [InlineData("https://192.168.1.93/micachito-api/web", "https://192.168.1.93/micachito-api/web/")] // https también en local
    public void Https_se_permite_en_cualquier_destino(string entrada, string esperado)
    {
        Assert.True(ServidorUrl.TryNormalizar(entrada, out var url, out _));
        Assert.Equal(esperado, url);
    }

    [Theory]
    [InlineData("servidor.ejemplo.mx/api", "https://servidor.ejemplo.mx/api/")]   // público sin esquema => https
    [InlineData("8.8.8.8", "https://8.8.8.8/")]
    [InlineData("127.0.0.1:8080/micachito-api/web", "http://127.0.0.1:8080/micachito-api/web/")] // local sin esquema => http
    [InlineData("192.168.1.93/micachito-api/web", "http://192.168.1.93/micachito-api/web/")]
    [InlineData("laptop-jqnd2mnk", "http://laptop-jqnd2mnk/")]
    public void Sin_esquema_se_asume_http_si_es_local_y_https_si_es_publico(string entrada, string esperado)
    {
        Assert.True(ServidorUrl.TryNormalizar(entrada, out var url, out _));
        Assert.Equal(esperado, url);
    }

    [Fact]
    public void La_configuracion_de_la_demo_por_USB_sigue_siendo_valida_y_no_cambia()
    {
        const string demo = "http://127.0.0.1:8080/micachito-api/web/";
        Assert.True(ServidorUrl.TryNormalizar(demo, out var url, out _));
        Assert.Equal(demo, url);
    }

    [Theory]
    [InlineData("http://h:8080/a/", "http://h:8080/a", true)]
    [InlineData("HTTP://H:8080/A/", "http://h:8080/a/", true)]
    [InlineData("http://h:8080/a/", "http://h:8081/a/", false)]
    [InlineData("http://h/a/", "https://h/a/", false)]
    [InlineData(null, "", true)]
    public void SonIguales_ignora_mayusculas_y_barra_final(string? a, string? b, bool esperado) =>
        Assert.Equal(esperado, ServidorUrl.SonIguales(a, b));
}

/// <summary>Corrección 1: el panel Servidor solo se habilita con un gesto deliberado.</summary>
public class DesbloqueoPorToquesTests
{
    private static readonly DateTime T0 = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Siete_toques_seguidos_habilitan_el_panel()
    {
        var d = new DesbloqueoPorToques();
        for (var i = 0; i < DesbloqueoPorToques.ToquesRequeridos - 1; i++)
        {
            Assert.False(d.RegistrarToque(T0.AddMilliseconds(i * 300)));
        }

        Assert.True(d.RegistrarToque(T0.AddMilliseconds((DesbloqueoPorToques.ToquesRequeridos - 1) * 300)));
    }

    [Fact]
    public void Un_toque_aislado_o_pocos_toques_no_habilitan_el_panel()
    {
        var d = new DesbloqueoPorToques();
        for (var i = 0; i < DesbloqueoPorToques.ToquesRequeridos - 1; i++)
        {
            Assert.False(d.RegistrarToque(T0.AddMilliseconds(i * 100)));
        }
    }

    [Fact]
    public void Una_pausa_mayor_a_la_ventana_reinicia_la_cuenta()
    {
        var d = new DesbloqueoPorToques();
        for (var i = 0; i < 5; i++)
        {
            d.RegistrarToque(T0.AddMilliseconds(i * 200));
        }

        // pausa > 2 s: los toques anteriores ya no cuentan
        var t = T0.AddSeconds(10);
        Assert.False(d.RegistrarToque(t));
        for (var i = 1; i < DesbloqueoPorToques.ToquesRequeridos - 1; i++)
        {
            Assert.False(d.RegistrarToque(t.AddMilliseconds(i * 200)));
        }

        Assert.True(d.RegistrarToque(t.AddMilliseconds((DesbloqueoPorToques.ToquesRequeridos - 1) * 200)));
    }

    [Fact]
    public void Tras_habilitar_la_cuenta_vuelve_a_cero()
    {
        var d = new DesbloqueoPorToques();
        var t = T0;
        for (var i = 0; i < DesbloqueoPorToques.ToquesRequeridos; i++)
        {
            d.RegistrarToque(t = t.AddMilliseconds(100));
        }

        Assert.False(d.RegistrarToque(t.AddMilliseconds(100)));
    }
}

/// <summary>Corrección 3: al cambiar de servidor se limpian sesión y carrito; con la misma dirección no.</summary>
public class CambioServidorTests
{
    private sealed class Escenario
    {
        public string Vigente = "http://127.0.0.1:8080/micachito-api/web/";
        public string Predeterminada = "http://127.0.0.1:8080/micachito-api/web/";
        public readonly List<string> Eventos = new();
        public bool FallaSesion;
        public bool FallaCarrito;

        public CambioServidor Crear() => new(
            () => Vigente,
            () => Predeterminada,
            url => { Eventos.Add("guardar:" + url); Vigente = url; },
            () => { Eventos.Add("restablecer"); Vigente = Predeterminada; },
            () =>
            {
                Eventos.Add("sesion");
                return FallaSesion ? Task.FromException(new InvalidOperationException("sesion")) : Task.CompletedTask;
            },
            () =>
            {
                Eventos.Add("carrito");
                return FallaCarrito ? Task.FromException(new InvalidOperationException("carrito")) : Task.CompletedTask;
            });
    }

    [Fact]
    public async Task Servidor_distinto_limpia_sesion_y_carrito_ANTES_de_guardar()
    {
        var e = new Escenario();
        var r = await e.Crear().GuardarAsync("http://192.168.43.1/micachito-api/web/");

        Assert.Equal(ResultadoCambioServidor.Cambiado, r);
        Assert.Equal(new[] { "sesion", "carrito", "guardar:http://192.168.43.1/micachito-api/web/" }, e.Eventos);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080/micachito-api/web/")]
    [InlineData("http://127.0.0.1:8080/micachito-api/web")]    // sin barra final
    [InlineData("HTTP://127.0.0.1:8080/MICACHITO-API/WEB/")]   // mayúsculas
    public async Task La_misma_direccion_no_borra_sesion_ni_carrito(string url)
    {
        var e = new Escenario();
        var r = await e.Crear().GuardarAsync(url);

        Assert.Equal(ResultadoCambioServidor.SinCambios, r);
        Assert.DoesNotContain("sesion", e.Eventos);
        Assert.DoesNotContain("carrito", e.Eventos);
        Assert.Single(e.Eventos); // solo guardó
    }

    [Fact]
    public async Task Si_falla_la_limpieza_no_se_cambia_el_servidor()
    {
        var e = new Escenario { FallaSesion = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            e.Crear().GuardarAsync("http://192.168.1.93/micachito-api/web/"));

        Assert.DoesNotContain(e.Eventos, x => x.StartsWith("guardar:"));
        Assert.Equal("http://127.0.0.1:8080/micachito-api/web/", e.Vigente);
    }

    [Fact]
    public async Task Si_falla_el_borrado_del_carrito_tampoco_se_guarda()
    {
        var e = new Escenario { FallaCarrito = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            e.Crear().GuardarAsync("http://192.168.1.93/micachito-api/web/"));

        Assert.DoesNotContain(e.Eventos, x => x.StartsWith("guardar:"));
    }

    [Fact]
    public async Task Restablecer_a_otra_direccion_limpia_y_si_ya_es_la_predeterminada_no()
    {
        var e = new Escenario { Vigente = "http://192.168.1.93/micachito-api/web/" };
        Assert.Equal(ResultadoCambioServidor.Cambiado, await e.Crear().RestablecerAsync());
        Assert.Equal(new[] { "sesion", "carrito", "restablecer" }, e.Eventos);

        e.Eventos.Clear();
        Assert.Equal(ResultadoCambioServidor.SinCambios, await e.Crear().RestablecerAsync());
        Assert.Equal(new[] { "restablecer" }, e.Eventos);
    }
}
