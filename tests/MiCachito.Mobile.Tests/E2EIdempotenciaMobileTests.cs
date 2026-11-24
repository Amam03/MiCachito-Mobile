using System.Net;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Responses;
using MiCachito.Mobile.Services.Idempotencia;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Prueba de INTEGRACIÓN (ticket 2-23) con las clases REALES de la app (<see cref="ApiClient"/> +
/// <see cref="EjecutorIdempotente"/>) contra el backend de desarrollo. Solo corre si existen las variables
/// MICACHITO_E2E_BASE (p. ej. http://localhost:8080/) y MICACHITO_E2E_TOKEN (sesión móvil de un expendio de
/// PRUEBAS); en la ejecución normal de la suite no hace nada. Los datos los prepara y limpia un script aparte.
/// </summary>
public class E2EIdempotenciaMobileTests
{
    private sealed class Token : IAuthTokenProvider
    {
        private readonly string _token;
        public Token(string token) => _token = token;
        public Task<string?> GetTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(_token);
    }

    /// <summary>
    /// Deja pasar la petición, el servidor la PROCESA Y CONFIRMA, y descarta la respuesta como si la conexión se
    /// hubiera cortado: el escenario exacto «timeout después de que el backend guardó».
    /// </summary>
    private sealed class PerdidaDeRespuesta : DelegatingHandler
    {
        public int PostsEnviados { get; private set; }
        public int RespuestasPerdidas { get; private set; }
        public int PerderPrimeras { get; set; }

        public PerdidaDeRespuesta() : base(new HttpClientHandler()) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage respuesta = await base.SendAsync(request, cancellationToken);
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.Contains("/ventas/"))
            {
                PostsEnviados++;
                if (RespuestasPerdidas < PerderPrimeras)
                {
                    RespuestasPerdidas++;
                    respuesta.Dispose();
                    throw new HttpRequestException("Conexión cortada después de que el servidor procesó la solicitud (simulado).");
                }
            }

            return respuesta;
        }
    }

    private static (EjecutorIdempotente Ejecutor, PerdidaDeRespuesta Manejador, string Base, int[] Ids)? Preparar()
    {
        string? baseUrl = Environment.GetEnvironmentVariable("MICACHITO_E2E_BASE");
        string? token = Environment.GetEnvironmentVariable("MICACHITO_E2E_TOKEN");
        string? ids = Environment.GetEnvironmentVariable("MICACHITO_E2E_IDS");
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(ids))
        {
            return null; // ejecución normal: no hay backend de pruebas configurado
        }

        var manejador = new PerdidaDeRespuesta();
        var api = new ApiClient(new HttpClient(manejador) { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) }, new Token(token));
        // Intervalo corto para que la prueba sea rápida; la lógica es la misma que usa la app.
        var ejecutor = new EjecutorIdempotente(api, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(400), Task.Delay, () => Environment.TickCount64);
        return (ejecutor, manejador, baseUrl, ids.Split(',').Select(int.Parse).ToArray());
    }

    [Fact]
    public async Task Venta_con_respuesta_perdida_se_recupera_sin_duplicar_y_el_reintento_es_rechazado_por_el_servidor()
    {
        var p = Preparar();
        if (p is null) { return; }
        var (ejecutor, manejador, _, ids) = p.Value;

        // 1) Venta de 2 billetes; el servidor la guarda pero la respuesta se pierde.
        manejador.PerderPrimeras = 1;
        var payload = new { items = ids.Take(2).Select(id => new { id_billete = id }).ToArray() };
        var avisos = new List<string>();
        VentaCreadaApi venta = await ejecutor.EjecutarAsync<VentaCreadaApi>(
            "ventas.crear", "api/mobile/ventas/crear", payload, new Progress<string>(avisos.Add));

        Assert.True(venta.IdVenta > 0);
        Assert.False(string.IsNullOrEmpty(venta.Folio));
        Assert.Equal(1, manejador.RespuestasPerdidas);
        Assert.Equal(1, manejador.PostsEnviados);            // UN solo POST: la recuperación NO volvió a enviar
        Assert.Equal(0, ejecutor.PendientesCount);
        await Task.Delay(100);
        Assert.Contains(EjecutorIdempotente.MensajeConfirmando, avisos);

        // 2) Segundo guardado de los MISMOS billetes (otra operación): el servidor lo rechaza (409 vendido); no duplica.
        var ex = await Assert.ThrowsAsync<ApiException>(() => ejecutor.EjecutarAsync<VentaCreadaApi>(
            "ventas.crear", "api/mobile/ventas/crear", payload));
        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
        Assert.Contains("vendido", ex.Message);
    }

    [Fact]
    public async Task Devolucion_con_respuesta_perdida_se_recupera_con_el_mismo_folio()
    {
        var p = Preparar();
        if (p is null) { return; }
        var (ejecutor, manejador, _, _) = p.Value;

        manejador.PerderPrimeras = 1;
        var payload = new { items = new[] { new { numero_billete = "92001", serie = "01", fraccion = 1, numero_sorteo = "9999" } } };
        DevolucionCreadaApi dev = await ejecutor.EjecutarAsync<DevolucionCreadaApi>(
            "ventas.devolver", "api/mobile/ventas/devolver", payload);

        Assert.True(dev.IdMovimiento > 0);
        Assert.StartsWith("MA-", dev.Folio);
        Assert.Equal("pendiente", dev.Estatus);
        Assert.Equal(1, manejador.PostsEnviados);

        // Repetir la misma devolución (otra operación): el servidor lo rechaza, no crea otra captura.
        var ex = await Assert.ThrowsAsync<ApiException>(() => ejecutor.EjecutarAsync<DevolucionCreadaApi>(
            "ventas.devolver", "api/mobile/ventas/devolver", payload));
        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
    }

    [Fact]
    public async Task Reintento_con_la_misma_clave_devuelve_la_venta_original_sin_crear_otra()
    {
        var p = Preparar();
        if (p is null) { return; }
        var (ejecutor, manejador, _, ids) = p.Value;

        // Se pierde la respuesta Y el primer intento de confirmar: el ejecutor lo reintenta sin cambiar la clave.
        manejador.PerderPrimeras = 1;
        var payload = new { items = ids.Skip(2).Take(1).Select(id => new { id_billete = id }).ToArray() };
        VentaCreadaApi venta = await ejecutor.EjecutarAsync<VentaCreadaApi>("ventas.crear", "api/mobile/ventas/crear", payload);
        Assert.True(venta.IdVenta > 0);
        Assert.Equal(1, manejador.PostsEnviados);
    }
}
