using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Navigation;
using MiCachito.Mobile.Services;

namespace MiCachito.Mobile.ViewModels;

public partial class HomeViewModel : BaseViewModel
{
    private readonly ISessionService _sessionService;

    /// <summary>
    /// Carrito TEC persistido. Se inyecta para vaciarlo al cerrar sesion:
    /// vive en SecureStorage y sobrevive al cierre de la app, asi que sin
    /// esto el siguiente usuario del dispositivo veria los boletos ajenos.
    /// </summary>
    private readonly CarritoTecService _carritoTecService;
    private readonly IAuthService _authService;
    private readonly INavigationService _navigationService;

    [ObservableProperty]
    private string username = string.Empty;

    [ObservableProperty]
    private string tipoUsuario = string.Empty;

    [ObservableProperty]
    private string sede = string.Empty;

    /// <summary>
    /// Saldo mostrado en el encabezado de la pestaña (patron Gestion).
    /// Inicial en $0.00: se calculara desde el backend cuando exista la
    /// conexion; por ahora no la hay (fase solo-interfaz).
    /// </summary>
    [ObservableProperty]
    private string saldo = "$0.00";

    // ── Visibilidad de botones por Permisos de Venta (regla spec Expendios §7/§14):
    // la fuente de verdad es el expendio, NO esta pantalla. Desde Fase 1 se leen
    // de la sesión mobile (datosBilletero del login/verify). ──

    /// <summary>True para mostrar el botón Sorteos Tec.</summary>
    [ObservableProperty]
    private bool muestraSorteosTec = true;

    /// <summary>True para mostrar el botón Tiempo Aire.</summary>
    [ObservableProperty]
    private bool muestraTiempoAire = true;

    /// <summary>True para mostrar el botón LOTENAL.</summary>
    [ObservableProperty]
    private bool muestraLotenal = true;

    public HomeViewModel(
        ISessionService sessionService,
        IAuthService authService,
        INavigationService navigationService,
        CarritoTecService carritoTecService,
        CreditoTaeService creditoTae)
    {
        _creditoTae = creditoTae;
        Saldo = CreditoTaeService.SaldoTexto(creditoTae.Ultimo);
        creditoTae.Cambio += c => Saldo = CreditoTaeService.SaldoTexto(c);
        _sessionService = sessionService;
        _authService = authService;
        _navigationService = navigationService;
        _carritoTecService = carritoTecService;
        Title = "Vender";
    }

    private readonly CreditoTaeService _creditoTae;

    public async Task LoadAsync()
    {
        _ = _creditoTae.RefrescarSilenciosoAsync();   // saldo real del encabezado (Ticket 1-26)
        // Refrescar la sesión contra el backend en cada visita a Vender para
        // que los cambios de Permisos de Venta hechos desde Escritorio se
        // reflejen SIN cerrar sesión (GET api/mobile/auth/verify ya trae el
        // billetero actualizado). Si falla por red, se conserva la sesión
        // cacheada; si el token expiró (401) se va a Login.
        await RefrescarSesionDesdeServidorAsync();

        var session = _sessionService.CurrentSession ?? await _sessionService.LoadAsync();
        var expendio = session?.Expendio;
        var billetero = session?.Billetero;

        if (expendio is null)
        {
            return;
        }

        Username = billetero?.NombreCompleto ?? expendio.Usuario ?? string.Empty;
        TipoUsuario = "Expendio";
        Sede = $"Expendio: {expendio.Usuario}";

        CargarPermisosVenta();
    }

    /// <summary>
    /// Revalida el token (GET api/mobile/auth/verify) y actualiza la sesión
    /// persistida con el expendio/billetero más recientes. Es el mecanismo que
    /// sincroniza Escritorio → Mobile sin logout: los Permisos de Venta son
    /// compartidos a nivel billetero y se editan también desde Desktop.
    /// </summary>
    private async Task RefrescarSesionDesdeServidorAsync()
    {
        try
        {
            var verify = await _authService.VerifyAsync();
            if (verify is not null)
            {
                await _sessionService.UpdateAsync(verify);
            }
        }
        catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            await _sessionService.ClearAsync();
            await _navigationService.NavigateToLoginAsync();
        }
        catch (Exception)
        {
            // Sin conexión: se conserva la sesión cacheada.
        }
    }

    /// <summary>
    /// Botones de Vender según los Permisos de Venta del expendio autenticado
    /// (única fuente de verdad: la configuración hecha en Gestión/Expendios
    /// desde Desktop; llega en el login/verify mobile via datosBilletero()).
    /// Mapeo decidido con el usuario (2026-09-14, actualizado 2026-09-16):
    /// - Tiempo Aire -> tiene_tiempo_aire
    /// - Sorteos Tec -> tiene_prod_digitales
    /// - Lotenal -> tiene_lotenal (columna nueva aprobada 2026-09-16,
    ///   DEFAULT 1: los billeteros existentes conservan el botón visible).
    /// </summary>
    private void CargarPermisosVenta()
    {
        var billetero = _sessionService.CurrentSession?.Billetero
            ?? _sessionService.LoadAsync().GetAwaiter().GetResult()?.Billetero;

        if (billetero is null)
        {
            MuestraSorteosTec = true;
            MuestraTiempoAire = true;
            MuestraLotenal = true;
            return;
        }

        MuestraSorteosTec = billetero.TieneProdDigitales == 1;
        MuestraTiempoAire = billetero.TieneTiempoAire == 1;
        MuestraLotenal = billetero.TieneLotenal == 1;
    }

    [RelayCommand]
    private async Task CerrarSesionAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;

        try
        {
            try
            {
                await _authService.LogoutAsync();
            }
            catch (Exception)
            {
                // El logout remoto puede fallar; la sesión local se borra igualmente.
            }

            try
            {
                await _sessionService.ClearAsync();
            }
            catch (Exception)
            {
            }

            // El carrito TEC vive en SecureStorage: se vacía al cerrar sesión
            // para que el siguiente usuario del dispositivo no vea (ni
            // intente vender) los boletos del anterior.
            try
            {
                await _carritoTecService.VaciarAsync();
            }
            catch (Exception)
            {
            }

            await _navigationService.NavigateToLoginAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task TiempoAireAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;

        try
        {
            await _navigationService.NavigateToTiempoAireAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LotenalAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;

        try
        {
            await _navigationService.NavigateToSorteosLotenalAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SorteosTecAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;

        try
        {
            if (Shell.Current is not null)
            {
                await Shell.Current.GoToAsync(nameof(Views.SorteosTecPage));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
