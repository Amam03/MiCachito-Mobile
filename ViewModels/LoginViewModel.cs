using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Helpers;
using MiCachito.Mobile.Navigation;
using MiCachito.Mobile.Services;

namespace MiCachito.Mobile.ViewModels;

public partial class LoginViewModel : BaseViewModel
{
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;
    private readonly INavigationService _navigationService;

    [ObservableProperty]
    private string usuario = string.Empty;

    [ObservableProperty]
    private string password = string.Empty;

    [ObservableProperty]
    private string mensaje = string.Empty;

    // --- Servidor (dirección de la API configurable sin recompilar) ---

    private readonly CambioServidor _cambioServidor;
    private readonly DesbloqueoPorToques _desbloqueo = new();

    /// <summary>
    /// El panel Servidor está oculto por defecto: se habilita con el gesto de
    /// <see cref="DesbloqueoPorToques.ToquesRequeridos"/> toques seguidos en el logo.
    /// Se vuelve a ocultar al recrearse la pantalla (el ViewModel es transitorio).
    /// </summary>
    [ObservableProperty]
    private bool servidorHabilitado;

    [ObservableProperty]
    private bool mostrarServidor;

    /// <summary>Texto del campo de edición de la dirección del servidor.</summary>
    [ObservableProperty]
    private string direccionServidor = AppSettings.BaseUrl;

    /// <summary>Dirección vigente (la que usan las peticiones), mostrada bajo el login.</summary>
    [ObservableProperty]
    private string servidorActual = AppSettings.BaseUrl;

    [ObservableProperty]
    private string servidorMensaje = string.Empty;

    public LoginViewModel(
        IAuthService authService,
        ISessionService sessionService,
        INavigationService navigationService,
        CarritoTecService carritoTecService)
    {
        _authService = authService;
        _sessionService = sessionService;
        _navigationService = navigationService;
        Title = "Inicio de sesión";

        // Mismos borrados que el cierre de sesión (sesión y carrito TEC en SecureStorage), sin logout remoto.
        _cambioServidor = new CambioServidor(
            () => AppSettings.BaseUrl,
            () => AppSettings.UrlPredeterminada,
            AppSettings.GuardarUrl,
            AppSettings.RestablecerUrl,
            () => _sessionService.ClearAsync(),
            () => carritoTecService.VaciarAsync());
    }

    /// <summary>Toque en el logo: al completar el gesto se habilita y abre el panel Servidor.</summary>
    [RelayCommand]
    private void ToqueLogo()
    {
        if (ServidorHabilitado || !_desbloqueo.RegistrarToque(DateTime.UtcNow))
        {
            return;
        }

        ServidorHabilitado = true;
        DireccionServidor = AppSettings.BaseUrl;
        ServidorMensaje = string.Empty;
        MostrarServidor = true;
    }

    [RelayCommand]
    private void AlternarServidor()
    {
        MostrarServidor = !MostrarServidor;
        if (MostrarServidor)
        {
            DireccionServidor = AppSettings.BaseUrl;
            ServidorMensaje = string.Empty;
        }
    }

    /// <summary>Prueba la dirección escrita (GET anónimo a auth/verify; no inicia sesión ni escribe datos).</summary>
    [RelayCommand]
    private async Task ProbarServidorAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!ServidorUrl.TryNormalizar(DireccionServidor, out var url, out var error))
        {
            ServidorMensaje = error ?? "Dirección no válida.";
            return;
        }

        IsBusy = true;
        ServidorMensaje = "Probando conexión...";
        try
        {
            using var http = new HttpClient();
            var resultado = await ServidorConexionProbe.ProbarAsync(http, url);
            ServidorMensaje = resultado.Mensaje;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private const string MensajeCambioServidor =
        "Se limpiaron la sesión y el carrito locales del servidor anterior.";

    private const string MensajeFalloLimpieza =
        "No se pudieron limpiar los datos locales; no se cambió el servidor. Intente de nuevo.";

    /// <summary>
    /// Guarda la dirección (solo http:// local/privado o https://). Si es un servidor distinto se limpian la
    /// sesión y el carrito TEC locales (pertenecen al servidor anterior); con la misma dirección no se borra nada.
    /// </summary>
    [RelayCommand]
    private async Task GuardarServidorAsync()
    {
        if (!ServidorUrl.TryNormalizar(DireccionServidor, out var url, out var error))
        {
            ServidorMensaje = error ?? "Dirección no válida.";
            return;
        }

        try
        {
            var resultado = await _cambioServidor.GuardarAsync(url);
            ServidorMensaje = resultado == ResultadoCambioServidor.Cambiado
                ? "Servidor guardado. " + MensajeCambioServidor
                : "Servidor guardado.";
        }
        catch (Exception)
        {
            ServidorMensaje = MensajeFalloLimpieza;
            return;
        }

        DireccionServidor = url;
        ServidorActual = url;
    }

    /// <summary>Descarta la dirección guardada y vuelve a la predeterminada del APK.</summary>
    [RelayCommand]
    private async Task RestablecerServidorAsync()
    {
        try
        {
            var resultado = await _cambioServidor.RestablecerAsync();
            ServidorMensaje = resultado == ResultadoCambioServidor.Cambiado
                ? "Se restableció la dirección predeterminada. " + MensajeCambioServidor
                : "Se restableció la dirección predeterminada.";
        }
        catch (Exception)
        {
            ServidorMensaje = MensajeFalloLimpieza;
            return;
        }

        DireccionServidor = AppSettings.BaseUrl;
        ServidorActual = AppSettings.BaseUrl;
    }

    [RelayCommand]
    private async Task IngresarAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Usuario) || string.IsNullOrWhiteSpace(Password))
        {
            Mensaje = "Ingrese usuario y contraseña";
            return;
        }

        IsBusy = true;
        Mensaje = string.Empty;

        try
        {
            // Etiqueta del dispositivo para mobile_sesiones (pantalla Cuenta).
            var response = await _authService.LoginAsync(
                Usuario.Trim(),
                Password,
                DeviceInfo.Current.Name);

            if (response is null
                || string.IsNullOrEmpty(response.Token)
                || response.Expendio is null)
            {
                Mensaje = "No se pudo iniciar sesión. Intente de nuevo.";
                return;
            }

            await _sessionService.SaveAsync(response, DeviceInfo.Current.Name, rememberMe: false);
            await _navigationService.NavigateToHomeAsync();
        }
        catch (ApiException ex)
        {
            Mensaje = ex.ServerMessage ?? "Error de autenticación. Intente de nuevo.";
        }
        catch (Exception)
        {
            Mensaje = "No se pudo conectar con el servidor. Intente más tarde.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
