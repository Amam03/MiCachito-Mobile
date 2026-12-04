using MiCachito.Mobile.Helpers;

namespace MiCachito.Mobile.Services;

public enum ResultadoCambioServidor
{
    /// <summary>La dirección es la misma: no se borró ningún dato local.</summary>
    SinCambios,

    /// <summary>Servidor distinto: se limpiaron la sesión y el carrito locales y se guardó la dirección.</summary>
    Cambiado
}

/// <summary>
/// Coordina el cambio de servidor. Lógica pura (sin MAUI): las acciones se inyectan, así el orden y las
/// condiciones se prueban con pruebas unitarias.
///
/// Si el servidor cambia se borran los datos locales que pertenecen al servidor anterior: la sesión
/// (token) y el carrito TEC (SecureStorage). Se reutilizan los mismos borrados del cierre de sesión
/// (ISessionService.ClearAsync y CarritoTecService.VaciarAsync). NO se llama al logout remoto: el
/// servidor anterior puede no estar disponible y el token no sirve en el nuevo. Con la misma dirección
/// no se borra nada.
///
/// Primero se limpia y después se guarda: si la limpieza falla, la excepción se propaga y la dirección
/// NO cambia (no queda un servidor nuevo con datos del anterior).
/// </summary>
public sealed class CambioServidor
{
    private readonly Func<string> _urlVigente;
    private readonly Func<string> _urlPredeterminada;
    private readonly Action<string> _guardar;
    private readonly Action _restablecer;
    private readonly Func<Task> _limpiarSesion;
    private readonly Func<Task> _limpiarCarrito;

    public CambioServidor(
        Func<string> urlVigente,
        Func<string> urlPredeterminada,
        Action<string> guardar,
        Action restablecer,
        Func<Task> limpiarSesion,
        Func<Task> limpiarCarrito)
    {
        _urlVigente = urlVigente;
        _urlPredeterminada = urlPredeterminada;
        _guardar = guardar;
        _restablecer = restablecer;
        _limpiarSesion = limpiarSesion;
        _limpiarCarrito = limpiarCarrito;
    }

    /// <param name="urlNormalizada">Dirección ya validada con <see cref="ServidorUrl.TryNormalizar"/>.</param>
    public async Task<ResultadoCambioServidor> GuardarAsync(string urlNormalizada)
    {
        var cambia = !ServidorUrl.SonIguales(_urlVigente(), urlNormalizada);
        if (cambia)
        {
            await LimpiarDatosLocalesAsync().ConfigureAwait(false);
        }

        _guardar(urlNormalizada);
        return cambia ? ResultadoCambioServidor.Cambiado : ResultadoCambioServidor.SinCambios;
    }

    public async Task<ResultadoCambioServidor> RestablecerAsync()
    {
        var cambia = !ServidorUrl.SonIguales(_urlVigente(), _urlPredeterminada());
        if (cambia)
        {
            await LimpiarDatosLocalesAsync().ConfigureAwait(false);
        }

        _restablecer();
        return cambia ? ResultadoCambioServidor.Cambiado : ResultadoCambioServidor.SinCambios;
    }

    private async Task LimpiarDatosLocalesAsync()
    {
        await _limpiarSesion().ConfigureAwait(false);
        await _limpiarCarrito().ConfigureAwait(false);
    }
}
