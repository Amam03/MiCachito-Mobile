namespace MiCachito.Mobile.Api;

/// <summary>
/// Reescribe cada petición hacia el servidor configurado EN ESE MOMENTO.
///
/// El HttpClient se crea con una dirección marcador (<see cref="BaseMarcador"/>) y este handler
/// sustituye esquema, host, puerto y prefijo por la URL vigente. Así, al cambiar el servidor desde
/// la app, también lo ven los servicios singleton que ya conservan su IApiClient (BaseAddress no
/// se puede modificar tras la primera petición), sin reiniciar la aplicación.
/// </summary>
public sealed class ServidorActualHandler : DelegatingHandler
{
    /// <summary>Dirección ficticia (TLD .invalid reservado) usada como BaseAddress del HttpClient.</summary>
    public static readonly Uri BaseMarcador = new("http://servidor.micachito.invalid/");

    private readonly Func<string> _obtenerBaseUrl;

    public ServidorActualHandler(Func<string> obtenerBaseUrl)
    {
        _obtenerBaseUrl = obtenerBaseUrl ?? throw new ArgumentNullException(nameof(obtenerBaseUrl));
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri;
        if (uri is not null
            && uri.IsAbsoluteUri
            && string.Equals(uri.Host, BaseMarcador.Host, StringComparison.OrdinalIgnoreCase))
        {
            var baseActual = _obtenerBaseUrl().TrimEnd('/');
            request.RequestUri = new Uri(baseActual + uri.PathAndQuery, UriKind.Absolute);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
