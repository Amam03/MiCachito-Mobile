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
/// ViewModel de la pantalla de selección de monto para un proveedor de Tiempo Aire.
/// Recibe el Id del proveedor vía QueryProperty (navegación Shell).
/// Al seleccionar un monto, navega a la pantalla de número telefónico.
/// E6.9: los montos válidos vienen del backend (catálogo de TiempoAireService).
/// </summary>
[QueryProperty(nameof(ProveedorIdStr), "proveedorId")]
public partial class MontosTiempoAireViewModel : BaseViewModel
{
    private readonly INavigationService _navigation;
    private readonly TiempoAireService _tiempoAire;
    private ProveedorTiempoAire? _proveedor;
    private int _idSolicitado;

    [ObservableProperty]
    private ObservableCollection<MontoTiempoAire> _montos = new();

    [ObservableProperty]
    private string _nombreProveedor = string.Empty;

    /// <summary>Mensaje cuando no se pudo cargar el proveedor o sus montos.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TieneError))]
    private string _mensajeError = string.Empty;

    public bool TieneError => !string.IsNullOrEmpty(MensajeError);

    [ObservableProperty]
    private Color _colorHeader = Color.FromArgb("#3A21DC");

    [ObservableProperty]
    private Color _textColorHeader = Colors.White;

    /// <summary>Degradado del encabezado (rediseño visual): tono del proveedor, de claro a oscuro.</summary>
    [ObservableProperty]
    private Brush _brushHeader = MiCachito.Mobile.Helpers.GradienteHelper.Crear(Color.FromArgb("#3A21DC"));

    /// <summary>Recurso del logo del operador (apariencia local por id_app).</summary>
    [ObservableProperty]
    private string _logoIcon = string.Empty;

    public MontosTiempoAireViewModel(INavigationService navigation, TiempoAireService tiempoAire)
    {
        _navigation = navigation;
        _tiempoAire = tiempoAire;
    }

    /// <summary>
    /// Id del proveedor recibido vía navegación Shell (como string).
    /// Al asignarse, carga los datos del proveedor.
    /// </summary>
    public string? ProveedorIdStr
    {
        get => _idSolicitado > 0 ? _idSolicitado.ToString() : null;
        set
        {
            if (int.TryParse(value, out var id))
            {
                _idSolicitado = id;
                _ = CargarProveedorAsync(id);
            }
        }
    }

    /// <summary>
    /// Carga el proveedor y sus montos VIGENTES desde el backend (catálogo en memoria de TiempoAireService);
    /// la apariencia (color/logo) sale de TiempoAireData por id_app.
    /// </summary>
    private async Task CargarProveedorAsync(int id)
    {
        MensajeError = string.Empty;
        try
        {
            var catalogo = await _tiempoAire.ObtenerProveedoresAsync().ConfigureAwait(true);
            var api = catalogo.FirstOrDefault(p => p.IdApp == id);
            if (api is null)
            {
                MensajeError = "Este proveedor no está disponible por el momento.";
                return;
            }

            _proveedor = TiempoAireData.DesdeBackend(api);
            NombreProveedor = _proveedor.DisplayText;
            ColorHeader = _proveedor.ColorTarjeta;
            BrushHeader = MiCachito.Mobile.Helpers.GradienteHelper.Crear(_proveedor.ColorTarjeta);
            LogoIcon = _proveedor.LogoIcon;
            TextColorHeader = Colors.White; // sobre el degradado oscuro siempre texto blanco
            Title = NombreProveedor;

            Montos = new ObservableCollection<MontoTiempoAire>(
                _proveedor.Montos.Select(m => new MontoTiempoAire { Valor = m }));
        }
        catch (ApiException ex)
        {
            MensajeError = string.IsNullOrWhiteSpace(ex.ServerMessage)
                ? "No se pudieron cargar los montos."
                : ex.ServerMessage!;
        }
        catch (Exception)
        {
            MensajeError = "Sin conexión con el servidor. Revisa tu red e inténtalo de nuevo.";
        }
    }

    /// <summary>Reintenta la carga de los montos (tras un error de red).</summary>
    [RelayCommand]
    private async Task ReintentarAsync()
    {
        if (_idSolicitado > 0)
        {
            await CargarProveedorAsync(_idSolicitado);
        }
    }

    /// <summary>
    /// Selección del monto: marca visualmente y navega a la pantalla de número telefónico.
    /// </summary>
    [RelayCommand]
    private async Task SeleccionarMontoAsync(MontoTiempoAire? monto)
    {
        if (monto is null || _proveedor is null)
        {
            return;
        }

        // Marca visual (deselecciona anteriores, selecciona el actual)
        foreach (var m in Montos)
        {
            m.IsSelected = false;
        }
        monto.IsSelected = true;

        // Navega a la pantalla de número telefónico con el proveedor y monto
        await _navigation.NavigateToNumeroTelefonoTiempoAireAsync(
            _proveedor.Id, monto.Valor);
    }

    /// <summary>
    /// Retrocede a la pantalla anterior (lista de proveedores).
    /// </summary>
    [RelayCommand]
    private Task GoBackAsync()
    {
        if (Shell.Current is not null)
        {
            return Shell.Current.GoToAsync("..");
        }

        return Task.CompletedTask;
    }
}
