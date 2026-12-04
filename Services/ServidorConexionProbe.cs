using System.Net;
using MiCachito.Mobile.Api;

namespace MiCachito.Mobile.Services;

public enum EstadoConexionServidor
{
    Correcto,
    NoEsMiCachito,
    RutaNoEncontrada,
    ErrorDelServidor,
    SinConexion,
    TiempoAgotado
}

/// <summary>Resultado de probar una dirección de servidor (mensaje listo para mostrar al usuario).</summary>
public sealed record ResultadoConexionServidor(EstadoConexionServidor Estado, string Mensaje, int? CodigoHttp = null)
{
    public bool EsCorrecto => Estado == EstadoConexionServidor.Correcto;
}

/// <summary>
/// Prueba de conectividad SIN escribir nada: un GET anónimo a api/mobile/auth/verify.
/// Un backend de Mi Cachito responde 401 con JSON (no hay token). No inicia sesión, no crea
/// sesiones ni modifica datos. Lógica pura (sin MAUI) para poder probarla con pruebas unitarias.
/// </summary>
public static class ServidorConexionProbe
{
    public static readonly TimeSpan TiempoMaximo = TimeSpan.FromSeconds(8);

    public static async Task<ResultadoConexionServidor> ProbarAsync(
        HttpClient http, string baseUrl, CancellationToken cancellationToken = default)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limite.CancelAfter(TiempoMaximo);

        try
        {
            using var peticion = new HttpRequestMessage(HttpMethod.Get, baseUrl + ApiEndpoints.MobileAuth.Verify);
            peticion.Headers.Accept.ParseAdd("application/json");

            using var respuesta = await http.SendAsync(peticion, limite.Token).ConfigureAwait(false);
            var codigo = (int)respuesta.StatusCode;
            var esJson = respuesta.Content.Headers.ContentType?.MediaType?
                .Contains("json", StringComparison.OrdinalIgnoreCase) == true;

            if (respuesta.StatusCode == HttpStatusCode.NotFound)
            {
                return new(EstadoConexionServidor.RutaNoEncontrada,
                    "El servidor responde, pero no encuentra la API. Revise que la dirección termine en /micachito-api/web/",
                    codigo);
            }

            if (codigo >= 500)
            {
                return new(EstadoConexionServidor.ErrorDelServidor,
                    $"El servidor respondió con un error interno (HTTP {codigo}).", codigo);
            }

            if (esJson && (respuesta.StatusCode == HttpStatusCode.Unauthorized
                           || respuesta.StatusCode == HttpStatusCode.Forbidden
                           || respuesta.StatusCode == HttpStatusCode.OK))
            {
                return new(EstadoConexionServidor.Correcto,
                    "Conexión correcta: el servidor de Mi Cachito responde.", codigo);
            }

            return new(EstadoConexionServidor.NoEsMiCachito,
                $"Hay un servidor en esa dirección, pero no parece ser el de Mi Cachito (HTTP {codigo}).", codigo);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(EstadoConexionServidor.TiempoAgotado,
                "El servidor no respondió a tiempo. Revise el cable USB / la red y que Apache esté activo.");
        }
        catch (HttpRequestException)
        {
            return new(EstadoConexionServidor.SinConexion,
                "No se pudo conectar con el servidor. Revise la dirección, el cable USB (adb reverse) o la red.");
        }
    }
}
