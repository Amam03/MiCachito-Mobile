using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Data;
using MiCachito.Mobile.Models.Entities;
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

    public TiempoAireViewModel(INavigationService navigation, TiempoAireService tiempoAire)
    {
        _navigation = navigation;
        _tiempoAire = tiempoAire;
        Title = "Tiempo Aire";
    }

    /// <summary>Se llama al aparecer la página: carga el catálogo si aún no se tiene.</summary>
    public async Task AlAparecerAsync()
    {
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
