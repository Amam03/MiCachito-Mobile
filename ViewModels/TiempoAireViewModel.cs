using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Data;
using MiCachito.Mobile.Models.Entities;
using MiCachito.Mobile.Models.Responses;
using MiCachito.Mobile.Navigation;
using MiCachito.Mobile.Services;

namespace MiCachito.Mobile.ViewModels;

/// <summary>
/// ViewModel de la pantalla de selección de proveedor de Tiempo Aire.
/// E6.9: los proveedores y sus montos vienen del backend (GET api/mobile/tiempo-aire/proveedores);
/// Data/TiempoAireData solo aporta la apariencia (colores y logos) por <c>id_app</c>.
/// Al seleccionar un proveedor, navega a MontosTiempoAirePage con su Id.
/// </summary>
public partial class TiempoAireViewModel : BaseViewModel
{
    private readonly INavigationService _navigation;
    private readonly TiempoAireService _tiempoAire;

    [ObservableProperty]
    private ObservableCollection<ProveedorTiempoAire> _proveedores = new();

    /// <summary>Mensaje cuando no se pudo cargar el catálogo (vacío si todo está bien).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TieneError))]
    private string _mensajeError = string.Empty;

    public bool TieneError => !string.IsNullOrEmpty(MensajeError);

    private readonly CreditoTaeService _credito;

    // Ticket 1-26: crédito TAE del backend (no se calcula en la app).
    [ObservableProperty]
    private string _creditoDisponible = "—";

    [ObservableProperty]
    private string _creditoAutorizado = "—";

    [ObservableProperty]
    private string _creditoConsumido = "—";

    [ObservableProperty]
    private string _creditoAbonado = "—";

    [ObservableProperty]
    private string _creditoReservado = "—";

    [ObservableProperty]
    private string _creditoAdeudo = "—";

    /// <summary>Aviso del backend: sin pagaré vigente, crédito agotado o servicio deshabilitado (vacío si todo está bien).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TieneAvisoCredito))]
    private string _avisoCredito = string.Empty;

    public bool TieneAvisoCredito => !string.IsNullOrEmpty(AvisoCredito);

    public TiempoAireViewModel(INavigationService navigation, TiempoAireService tiempoAire, CreditoTaeService credito)
    {
        _navigation = navigation;
        _tiempoAire = tiempoAire;
        _credito = credito;
        Title = "Tiempo Aire";
        _credito.Cambio += AplicarCredito;
        AplicarCredito(_credito.Ultimo);
    }

    private void AplicarCredito(CreditoTaeApi? c)
    {
        if (c is null)
        {
            CreditoDisponible = CreditoAutorizado = CreditoConsumido = CreditoAbonado = CreditoReservado = CreditoAdeudo = "—";
            AvisoCredito = string.Empty;
            return;
        }

        CreditoDisponible = CreditoTaeService.Moneda(c.Disponible);
        CreditoAutorizado = CreditoTaeService.Moneda(c.Autorizado);
        CreditoConsumido = CreditoTaeService.Moneda(c.Consumido);
        CreditoAbonado = CreditoTaeService.Moneda(c.Abonado);
        CreditoReservado = CreditoTaeService.Moneda(c.Reservado);
        CreditoAdeudo = CreditoTaeService.Moneda(c.Adeudo);
        // Disponible con pagaré por vencer: la app avisa (no bloquea). Sin disponible: el mensaje del backend.
        AvisoCredito = c.Estado == "disponible" ? (c.AvisoVencimiento ?? string.Empty) : CreditoTaeService.MensajeDe(c);
    }

    /// <summary>Lee el crédito del backend. Un fallo de red no borra la última lectura ni inventa cifras.</summary>
    private async Task ActualizarCreditoAsync()
    {
        try
        {
            await _credito.ActualizarAsync().ConfigureAwait(true);
        }
        catch (ApiException ex)
        {
            AvisoCredito = string.IsNullOrWhiteSpace(ex.ServerMessage) ? "No se pudo consultar tu crédito de Tiempo Aire." : ex.ServerMessage!;
        }
        catch (Exception)
        {
            AvisoCredito = "Sin conexión: no se pudo actualizar tu crédito de Tiempo Aire.";
        }
    }

    /// <summary>Refresco manual del crédito (botón de la pantalla).</summary>
    [RelayCommand]
    private Task ActualizarCreditoManualAsync() => ActualizarCreditoAsync();

    /// <summary>Se llama al aparecer la página: carga el catálogo si aún no se tiene.</summary>
    public async Task AlAparecerAsync()
    {
        // Entrar a Tiempo Aire siempre refresca el crédito (también al volver tras una recarga).
        await ActualizarCreditoAsync().ConfigureAwait(true);
        if (Proveedores.Count == 0)
        {
            await CargarProveedoresAsync(forzar: false).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task ReintentarAsync() => CargarProveedoresAsync(forzar: true);

    private async Task CargarProveedoresAsync(bool forzar)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        MensajeError = string.Empty;
        try
        {
            var lista = await _tiempoAire.ObtenerProveedoresAsync(forzar).ConfigureAwait(true);
            Proveedores = new ObservableCollection<ProveedorTiempoAire>(lista.Select(TiempoAireData.DesdeBackend));
            if (Proveedores.Count == 0)
            {
                MensajeError = "No hay proveedores de Tiempo Aire disponibles por el momento.";
            }
        }
        catch (ApiException ex)
        {
            MensajeError = string.IsNullOrWhiteSpace(ex.ServerMessage)
                ? "No se pudo cargar el catálogo de Tiempo Aire."
                : ex.ServerMessage!;
        }
        catch (Exception)
        {
            MensajeError = "Sin conexión con el servidor. Revisa tu red e inténtalo de nuevo.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Al seleccionar un proveedor, navega a su pantalla de montos.
    /// </summary>
    [RelayCommand]
    private async Task SeleccionarProveedorAsync(ProveedorTiempoAire proveedor)
    {
        if (proveedor is null)
        {
            return;
        }

        await _navigation.NavigateToMontosTiempoAireAsync(proveedor.Id);
    }
}
