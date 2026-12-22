using System.Globalization;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Responses;

namespace MiCachito.Mobile.Services;

/// <summary>
/// Crédito de Tiempo Aire del billetero de la sesión (Ticket 1-26): GET api/mobile/tiempo-aire/credito.
/// No calcula nada: presenta autorizado, consumido, reservado, disponible y adeudo tal como los informa el backend.
/// Singleton: conserva la última lectura para que las pantallas no muestren cifras inventadas mientras refrescan.
/// </summary>
public sealed class CreditoTaeService
{
    private const string Ruta = "api/mobile/tiempo-aire/credito";

    private readonly IApiClient _api;

    public CreditoTaeService(IApiClient api)
    {
        _api = api;
    }

    /// <summary>Última lectura del backend (null si aún no hay ninguna).</summary>
    public CreditoTaeApi? Ultimo { get; private set; }

    /// <summary>Se dispara cuando llega una lectura nueva (login, entrar a Tiempo Aire, tras una recarga, refresco manual).</summary>
    public event Action<CreditoTaeApi?>? Cambio;

    /// <exception cref="ApiException">Rechazo del backend.</exception>
    public async Task<CreditoTaeApi?> ActualizarAsync(CancellationToken cancellationToken = default)
    {
        CreditoTaeApi? r = await _api.GetAsync<CreditoTaeApi>(Ruta, cancellationToken).ConfigureAwait(false);
        Ultimo = r;
        Cambio?.Invoke(r);
        return r;
    }

    /// <summary>Se descarta al cerrar sesión: otro billetero no debe ver cifras ajenas.</summary>
    public void Limpiar()
    {
        Ultimo = null;
        Cambio?.Invoke(null);
    }

    /// <summary>Texto del encabezado «Saldo» de las pestañas: el disponible de Tiempo Aire que informa el backend ($0.00 si aún no hay lectura).</summary>
    public static string SaldoTexto(CreditoTaeApi? c) => Moneda(c?.Disponible ?? 0m);

    /// <summary>Refresca el saldo sin molestar al usuario: un fallo de red conserva la última lectura (nunca inventa cifras).</summary>
    public async Task RefrescarSilenciosoAsync()
    {
        try
        {
            await ActualizarAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Sin conexión o rechazo: se mantiene lo último que informó el backend.
        }
    }

    /// <summary>Importe con formato de moneda es-MX.</summary>
    public static string Moneda(decimal valor) => valor.ToString("C2", new CultureInfo("es-MX"));

    /// <summary>Texto para el estado que informa el backend (si el backend manda mensaje, ese manda).</summary>
    public static string MensajeDe(CreditoTaeApi? c)
    {
        if (c is null)
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(c.Mensaje))
        {
            return c.Mensaje!;
        }

        return c.Estado switch
        {
            "servicio_deshabilitado" => "El servicio de Tiempo Aire no está habilitado para tu cuenta.",
            "sin_pagare" => "No tienes un pagaré de Tiempo Aire vigente. Acude a tu Almacén para registrar uno.",
            "credito_agotado" => "Tu crédito de Tiempo Aire está agotado.",
            _ => string.Empty,
        };
    }

    /// <summary>true cuando el backend indica que se puede recargar (estado disponible).</summary>
    public static bool PuedeRecargar(CreditoTaeApi? c) => c is null || c.Estado == "disponible";
}
