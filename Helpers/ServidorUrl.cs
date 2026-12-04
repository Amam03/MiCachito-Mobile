using System.Net;
using System.Net.Sockets;

namespace MiCachito.Mobile.Helpers;

/// <summary>
/// Validación y normalización de la dirección del servidor (backend) que el usuario escribe
/// en la app. Lógica pura (sin MAUI): se cubre con pruebas unitarias.
///
/// Reglas:
///   - Se acepta con o sin esquema. Sin esquema se asume http:// para direcciones locales/privadas
///     y https:// para las públicas.
///   - Solo http o https, con host válido.
///   - http:// únicamente para destinos locales o privados (ver <see cref="EsHostLocal"/>); las
///     direcciones públicas exigen https://.
///   - Sin credenciales (usuario:clave@), sin query ni fragmento.
///   - Siempre termina en "/": ApiClient usa rutas relativas sin "/" inicial y, si falta
///     la barra final, se pierde el último segmento del prefijo (…/web + api/… = …/api/…).
/// </summary>
public static class ServidorUrl
{
    public const string MensajeHttpsPublico =
        "Las direcciones públicas deben usar https://. http:// solo se permite para localhost, " +
        "IPs privadas (10.x, 172.16-31.x, 192.168.x) y nombres locales (.local).";

    public static bool TryNormalizar(string? entrada, out string url, out string? error)
    {
        url = string.Empty;
        error = null;

        var texto = entrada?.Trim();
        if (string.IsNullOrEmpty(texto))
        {
            error = "Escriba la dirección del servidor.";
            return false;
        }

        var tieneEsquema = texto.Contains("://", StringComparison.Ordinal);
        var candidato = tieneEsquema ? texto : "http://" + texto;

        if (!Uri.TryCreate(candidato, UriKind.Absolute, out var uri))
        {
            error = "La dirección no es válida. Ejemplo: http://127.0.0.1:8080/micachito-api/web/";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "Solo se admiten direcciones http:// o https://.";
            return false;
        }

        if (string.IsNullOrEmpty(uri.Host))
        {
            error = "Falta el nombre o la IP del servidor.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "La dirección no debe incluir usuario ni contraseña.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "La dirección no debe incluir parámetros (?) ni fragmentos (#).";
            return false;
        }

        if (!EsHostLocal(uri))
        {
            if (!tieneEsquema)
            {
                // Sin esquema y destino público: se asume https:// (el reintento es seguro: el texto ya parseó como http://).
                uri = new Uri("https://" + texto, UriKind.Absolute);
            }
            else if (uri.Scheme == Uri.UriSchemeHttp)
            {
                error = MensajeHttpsPublico;
                return false;
            }
        }

        var normalizada = uri.GetLeftPart(UriPartial.Path);
        if (!normalizada.EndsWith('/'))
        {
            normalizada += "/";
        }

        url = normalizada;
        return true;
    }

    /// <summary>
    /// Compara dos direcciones sin validarlas: ignora mayúsculas y la barra final.
    /// Sirve para decidir si un "guardar" cambia realmente de servidor.
    /// </summary>
    public static bool SonIguales(string? a, string? b) =>
        string.Equals(Canonica(a), Canonica(b), StringComparison.OrdinalIgnoreCase);

    private static string Canonica(string? s) => (s ?? string.Empty).Trim().TrimEnd('/');

    /// <summary>
    /// Destino local o privado, donde se admite http:// (demostración por USB / red local):
    /// loopback, rangos privados IPv4 (10/8, 172.16/12, 192.168/16) y link-local, IPv6 local
    /// (::1, fc00::/7, fe80::/10) y nombres locales (localhost, *.local, *.lan, *.test, *.internal,
    /// *.localdomain, *.home.arpa y nombres de una sola etiqueta, p. ej. el nombre del equipo).
    /// </summary>
    public static bool EsHostLocal(Uri uri)
    {
        var host = uri.DnsSafeHost;
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            var sinZona = host.Split('%')[0];
            return IPAddress.TryParse(sinZona, out var ip) && EsIpLocal(ip);
        }

        var nombre = host.TrimEnd('.').ToLowerInvariant();
        if (nombre.Length == 0)
        {
            return false;
        }

        if (!nombre.Contains('.'))
        {
            return true; // una sola etiqueta: nombre de equipo / localhost
        }

        string[] sufijosLocales = [".localhost", ".local", ".lan", ".localdomain", ".home.arpa", ".internal", ".test"];
        return sufijosLocales.Any(s => nombre.EndsWith(s, StringComparison.Ordinal));
    }

    private static bool EsIpLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return ip.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC; // fe80::/10 y fc00::/7
        }

        return false;
    }
}
