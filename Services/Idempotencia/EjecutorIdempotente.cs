using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Helpers;
using MiCachito.Mobile.Models.Responses;

namespace MiCachito.Mobile.Services.Idempotencia;

/// <summary>
/// No se pudo confirmar si la operación se guardó (timeout / sin conexión / el servidor sigue
/// procesando). NO se ha duplicado nada: la clave de la operación se CONSERVA y, si el usuario
/// vuelve a pulsar el botón con los mismos datos, se reutiliza para consultar su resultado.
/// </summary>
public sealed class ResultadoDesconocidoException : Exception
{
    public ResultadoDesconocidoException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Ejecuta POST de ventas/devoluciones con <c>Idempotency-Key</c> y recupera el resultado cuando
/// la respuesta se pierde (ticket 2-23):
///
/// 1. Una <b>clave (UUID) por intención</b> de guardado. Mientras el resultado sea desconocido, la
///    misma operación (mismos datos) REUTILIZA la clave; un simple reintento no genera una nueva.
/// 2. Éxito o rechazo DEFINITIVO del servidor (4xx: 409 vendido, 422, 403, 401…) → la intención se
///    resuelve (el siguiente intento será una operación nueva; el estatus del billete protege de todos modos).
/// 3. Timeout, sin conexión, 5xx o "aún en proceso" → resultado DESCONOCIDO: se consulta
///    GET api/mobile/ventas/operacion/{clave}. <c>completada</c> → se devuelve el resultado original
///    sin crear nada; <c>en_proceso</c> → se vuelve a consultar; <c>fallida</c> → rechazo definitivo;
///    404 «esa clave» (el servidor confirma que NUNCA la recibió) → se reenvía UNA vez con la MISMA clave.
/// 4. Si pasado el tiempo máximo sigue sin saberse, se lanza <see cref="ResultadoDesconocidoException"/>
///    y la clave queda guardada. Nunca se envía el mismo guardado con otra clave de forma automática.
///
/// Debe registrarse como singleton: las claves pendientes viven entre pantallas.
/// </summary>
public sealed class EjecutorIdempotente
{
    public const string MensajeConfirmando = "Confirmando el resultado de la operación…";
    public const string MensajeReenviando = "Reenviando la operación (misma clave)…";

    /// <summary>Tiempo máximo que se espera conocer el resultado tras perder la respuesta.</summary>
    public static readonly TimeSpan EsperaMaximaPorDefecto = TimeSpan.FromSeconds(60);

    /// <summary>Cada cuánto se vuelve a consultar mientras el servidor sigue procesando.</summary>
    public static readonly TimeSpan IntervaloPorDefecto = TimeSpan.FromSeconds(3);

    private readonly IApiClient _api;
    private readonly TimeSpan _esperaMaxima;
    private readonly TimeSpan _intervalo;
    private readonly Func<TimeSpan, CancellationToken, Task> _esperar;
    private readonly Func<long> _relojMs;

    /// <summary>identidad de la operación → clave de idempotencia (solo mientras el resultado es desconocido).</summary>
    private readonly ConcurrentDictionary<string, string> _pendientes = new();

    /// <summary>identidad → ejecución EN CURSO (Lazy&lt;Task&lt;T&gt;&gt;): dos llamadas idénticas simultáneas comparten una sola.</summary>
    private readonly ConcurrentDictionary<string, object> _enVuelo = new();

    public EjecutorIdempotente(IApiClient api)
        : this(api, EsperaMaximaPorDefecto, IntervaloPorDefecto, Task.Delay, () => Environment.TickCount64)
    {
    }

    /// <summary>Constructor de pruebas: tiempos y reloj inyectables.</summary>
    internal EjecutorIdempotente(
        IApiClient api,
        TimeSpan esperaMaxima,
        TimeSpan intervalo,
        Func<TimeSpan, CancellationToken, Task> esperar,
        Func<long> relojMs)
    {
        _api = api;
        _esperaMaxima = esperaMaxima;
        _intervalo = intervalo;
        _esperar = esperar;
        _relojMs = relojMs;
    }

    /// <summary>Cantidad de operaciones con resultado desconocido cuya clave se conserva.</summary>
    public int PendientesCount => _pendientes.Count;

    /// <summary>Clave pendiente de una operación (si su resultado sigue desconocido); null en otro caso.</summary>
    public string? ClavePendiente(string operacion, object payload)
        => _pendientes.TryGetValue(Identidad(operacion, payload), out var clave) ? clave : null;

    /// <summary>
    /// Envía <paramref name="payload"/> por POST a <paramref name="ruta"/> con su clave de idempotencia y
    /// devuelve la respuesta (la original, aunque se recupere tras un timeout).
    /// </summary>
    /// <param name="operacion">Nombre estable de la operación ("ventas.crear", "ventas.devolver"…).</param>
    /// <exception cref="ApiException">Rechazo definitivo del servidor (mismo mensaje que el backend).</exception>
    /// <exception cref="ResultadoDesconocidoException">No se pudo confirmar el resultado; la clave se conserva.</exception>
    public Task<T> EjecutarAsync<T>(
        string operacion,
        string ruta,
        object payload,
        IProgress<string>? progreso = null,
        CancellationToken cancellationToken = default)
    {
        // Defensa contra el doble toque: si la MISMA operación ya está en curso, no se inicia otra (ni otra clave):
        // la segunda llamada se une a la primera y recibe su mismo resultado. (La pantalla además bloquea el botón.)
        string identidad = Identidad(operacion, payload);
        var enCurso = (Lazy<Task<T>>)_enVuelo.GetOrAdd(
            identidad,
            _ => new Lazy<Task<T>>(() => EjecutarYLiberarAsync<T>(identidad, ruta, payload, progreso, cancellationToken)));
        return enCurso.Value;
    }

    /// <summary>
    /// Ejecuta la operación y retira la marca «en curso» DENTRO de la propia ejecución (antes de que la tarea
    /// termine): quien la espera, o una llamada posterior, nunca se une a una ejecución ya terminada.
    /// </summary>
    private async Task<T> EjecutarYLiberarAsync<T>(
        string identidad,
        string ruta,
        object payload,
        IProgress<string>? progreso,
        CancellationToken cancellationToken)
    {
        try
        {
            return await EjecutarInternoAsync<T>(identidad, ruta, payload, progreso, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _enVuelo.TryRemove(identidad, out _);
        }
    }

    private async Task<T> EjecutarInternoAsync<T>(
        string identidad,
        string ruta,
        object payload,
        IProgress<string>? progreso,
        CancellationToken cancellationToken)
    {
        string clave = _pendientes.GetOrAdd(identidad, _ => Guid.NewGuid().ToString());
        var cabeceras = new Dictionary<string, string> { [Constants.IdempotencyKeyHeader] = clave };

        (bool exito, T? valor) = await IntentarPostAsync<T>(identidad, ruta, payload, cabeceras, cancellationToken)
            .ConfigureAwait(false);
        if (exito)
        {
            return valor!;
        }

        // Resultado desconocido: se consulta con la MISMA clave hasta saberlo (o agotar la espera).
        progreso?.Report(MensajeConfirmando);
        long limite = _relojMs() + (long)_esperaMaxima.TotalMilliseconds;
        bool reenviado = false;

        while (true)
        {
            OperacionIdempotenteApi? op = null;
            try
            {
                op = await _api.GetAsync<OperacionIdempotenteApi>(
                        string.Format(CultureInfo.InvariantCulture, ApiEndpoints.MobileOperaciones.Operacion, clave),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound
                                          && (ex.ServerMessage ?? string.Empty).Contains("esa clave", StringComparison.OrdinalIgnoreCase))
            {
                // El servidor confirma que NUNCA recibió esta clave: reenviar UNA vez con la MISMA clave es seguro.
                if (!reenviado)
                {
                    reenviado = true;
                    progreso?.Report(MensajeReenviando);
                    (bool ok2, T? valor2) = await IntentarPostAsync<T>(identidad, ruta, payload, cabeceras, cancellationToken)
                        .ConfigureAwait(false);
                    if (ok2)
                    {
                        return valor2!;
                    }
                }
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new ResultadoDesconocidoException(
                    "Tu sesión expiró antes de confirmar el resultado. Inicia sesión y vuelve a pulsar el botón: " +
                    "se consultará la misma operación y no se duplicará nada.");
            }
            catch (ApiException)
            {
                // Otro error del servidor al consultar: se sigue intentando hasta agotar la espera.
            }
            catch (Exception ex) when (EsFalloDeRed(ex, cancellationToken))
            {
                // Sin conexión / timeout al consultar: se sigue intentando.
            }

            if (op is not null)
            {
                switch (op.Estado)
                {
                    case "completada":
                    {
                        T? original = ExtraerRespuestaOriginal<T>(op);
                        Resolver(identidad);
                        return original ?? throw new ApiException(
                            HttpStatusCode.InternalServerError,
                            "La operación se completó en el servidor pero no se pudo leer su resultado. Revisa el historial antes de repetirla.");
                    }
                    case "fallida":
                        Resolver(identidad);
                        throw new ApiException(
                            HttpStatusCode.Conflict,
                            string.IsNullOrWhiteSpace(op.Error)
                                ? "La operación no se pudo completar en el servidor; no se aplicó ningún cambio."
                                : op.Error);
                    default:
                        // en_proceso: el servidor aún trabaja. Se vuelve a consultar.
                        break;
                }
            }

            if (_relojMs() >= limite)
            {
                throw new ResultadoDesconocidoException(
                    "No fue posible confirmar si la operación se guardó (el servidor tarda en responder). " +
                    "No se ha duplicado nada: vuelve a pulsar el botón con los mismos datos y se consultará " +
                    "el resultado de la misma operación.");
            }

            await _esperar(_intervalo, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Un POST. Éxito → (true, valor). Rechazo definitivo → resuelve la intención y relanza el
    /// <see cref="ApiException"/>. Resultado desconocido → (false, default), la clave se conserva.
    /// Una cancelación del usuario se propaga y también conserva la clave.
    /// </summary>
    private async Task<(bool Exito, T? Valor)> IntentarPostAsync<T>(
        string identidad,
        string ruta,
        object payload,
        IReadOnlyDictionary<string, string> cabeceras,
        CancellationToken cancellationToken)
    {
        try
        {
            T? respuesta = await _api.PostAsync<T>(ruta, payload, cabeceras, cancellationToken).ConfigureAwait(false);
            if (respuesta is null)
            {
                return (false, default); // 2xx sin datos: no se sabe qué pasó → se consulta
            }

            Resolver(identidad);
            return (true, respuesta);
        }
        catch (ApiException ex) when (EsRechazoDefinitivo(ex))
        {
            Resolver(identidad);
            throw;
        }
        catch (ApiException)
        {
            return (false, default); // 5xx, 409 "aún en proceso", respuesta ilegible: desconocido
        }
        catch (Exception ex) when (EsFalloDeRed(ex, cancellationToken))
        {
            return (false, default);
        }
    }

    /// <summary>4xx (excepto 408 y el 409 «aún se está procesando»): el servidor respondió y NO aplicó la operación.</summary>
    internal static bool EsRechazoDefinitivo(ApiException ex)
    {
        int codigo = (int)ex.StatusCode;
        if (ex.StatusCode == HttpStatusCode.Conflict
            && (ex.ServerMessage ?? ex.Message).Contains("procesando", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return codigo >= 400 && codigo < 500 && ex.StatusCode != HttpStatusCode.RequestTimeout;
    }

    /// <summary>Timeout o falla de red (NO la cancelación pedida por el usuario).</summary>
    internal static bool EsFalloDeRed(Exception ex, CancellationToken cancellationToken)
    {
        if (ex is OperationCanceledException)
        {
            return !cancellationToken.IsCancellationRequested; // HttpClient.Timeout → TaskCanceledException sin token cancelado
        }

        return ex is HttpRequestException or IOException or TimeoutException;
    }

    private void Resolver(string identidad) => _pendientes.TryRemove(identidad, out _);

    /// <summary>Huella estable de la operación: mismos datos ⇒ misma intención ⇒ misma clave.</summary>
    private static string Identidad(string operacion, object payload)
    {
        string json = JsonSerializer.Serialize(payload, ApiJsonOptions.Default);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(operacion + "|" + json));
        return Convert.ToHexString(hash);
    }

    private static T? ExtraerRespuestaOriginal<T>(OperacionIdempotenteApi op)
    {
        if (op.Respuesta is not JsonElement raiz || raiz.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        if (raiz.TryGetProperty("success", out JsonElement ok) && ok.ValueKind == JsonValueKind.False)
        {
            return default;
        }

        return raiz.TryGetProperty("data", out JsonElement data)
            ? data.Deserialize<T>(ApiJsonOptions.Default)
            : default;
    }
}
