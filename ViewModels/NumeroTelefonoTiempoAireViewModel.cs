using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Data;
using MiCachito.Mobile.Models.Entities;
using MiCachito.Mobile.Models.Responses;
using MiCachito.Mobile.Services;

namespace MiCachito.Mobile.ViewModels;

/// <summary>
/// ViewModel de la pantalla de ingreso del número de teléfono para Tiempo Aire.
/// Recibe el Id del proveedor y el monto seleccionado vía QueryProperty (navegación Shell).
///
/// E6.9: «Finalizar» solicita una recarga REAL (POST api/mobile/tiempo-aire/recargas) con una
/// referencia de idempotencia por intención, sigue su estado cada pocos segundos y muestra el
/// resultado que informa el backend. Nunca se muestra éxito hasta que el backend lo confirma.
/// La validación de coincidencia entre campos se maneja aquí, no en la View.
/// </summary>
[QueryProperty(nameof(ProveedorIdStr), "proveedorId")]
[QueryProperty(nameof(MontoStr), "monto")]
public partial class NumeroTelefonoTiempoAireViewModel : BaseViewModel
{
    /// <summary>Qué muestra el panel de resultado.</summary>
    private enum Modo
    {
        Ninguno,
        Procesando,
        Exitosa,
        NoCompletada,
        Reembolsada,
        Verificando,
        EnSeguimiento,
        Rechazada,
        SinConfirmar,
        Desconocido,
    }

    private readonly TiempoAireService _tiempoAire;
    private ProveedorTiempoAire? _proveedor;
    private int _idSolicitado;
    private RecargaApi? _operacion;
    private Modo _modo = Modo.Ninguno;

    private readonly CreditoTaeService? _credito;

    public NumeroTelefonoTiempoAireViewModel(TiempoAireService tiempoAire, CreditoTaeService? credito = null)
    {
        _credito = credito;
        _tiempoAire = tiempoAire;
    }

    /// <summary>
    /// Texto del encabezado (nombre del proveedor + subproducto).
    /// </summary>
    [ObservableProperty]
    private string _nombreProveedor = string.Empty;

    /// <summary>
    /// Color de fondo del encabezado (color de marca del proveedor).
    /// </summary>
    [ObservableProperty]
    private Color _colorHeader = Color.FromArgb("#3A21DC");

    /// <summary>
    /// Color del texto del encabezado.
    /// </summary>
    [ObservableProperty]
    private Color _textColorHeader = Colors.White;

    /// <summary>Degradado del encabezado (rediseño visual): tono del proveedor, de claro a oscuro.</summary>
    [ObservableProperty]
    private Brush _brushHeader = MiCachito.Mobile.Helpers.GradienteHelper.Crear(Color.FromArgb("#3A21DC"));

    /// <summary>Recurso del logo del operador (apariencia local por id_app).</summary>
    [ObservableProperty]
    private string _logoIcon = string.Empty;

    /// <summary>
    /// Monto seleccionado en la pantalla anterior.
    /// </summary>
    [ObservableProperty]
    private decimal _montoSeleccionado;

    /// <summary>
    /// Texto a mostrar del monto (ej. "$50").
    /// </summary>
    public string MontoDisplay => $"${MontoSeleccionado}";

    /// <summary>
    /// Primer campo: número de teléfono ingresado por el usuario.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FinalizarCommand))]
    private string _numeroTelefono = string.Empty;

    /// <summary>
    /// Segundo campo: confirmación del número de teléfono.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FinalizarCommand))]
    private string _confirmarNumeroTelefono = string.Empty;

    /// <summary>
    /// Indica si se debe mostrar la palomita verde (ambos números coinciden y tienen 10 dígitos).
    /// </summary>
    [ObservableProperty]
    private bool _numerosCoinciden;

    /// <summary>
    /// Indica si se debe mostrar el mensaje de error en rojo (los números no coinciden).
    /// </summary>
    [ObservableProperty]
    private bool _numerosNoCoinciden;

    /// <summary>Aviso cuando los números coinciden pero el teléfono no es válido (se valida igual en el backend).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TieneErrorTelefono))]
    private string _errorTelefono = string.Empty;

    public bool TieneErrorTelefono => !string.IsNullOrEmpty(ErrorTelefono);

    /// <summary>Error al cargar el proveedor/catálogo (vacío si todo está bien).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TieneErrorCarga))]
    private string _errorCarga = string.Empty;

    public bool TieneErrorCarga => !string.IsNullOrEmpty(ErrorCarga);

    // ---------------- Panel de resultado ----------------

    [ObservableProperty]
    private bool _mostrarPanel;

    [ObservableProperty]
    private string _tituloPanel = string.Empty;

    [ObservableProperty]
    private string _mensajePanel = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TieneDetalle))]
    private string _detallePanel = string.Empty;

    public bool TieneDetalle => !string.IsNullOrEmpty(DetallePanel);

    [ObservableProperty]
    private bool _mostrarIndicador;

    [ObservableProperty]
    private bool _puedeRecuperar;

    [ObservableProperty]
    private bool _puedeConsultar;

    [ObservableProperty]
    private bool _puedeReintentar;

    [ObservableProperty]
    private bool _puedeAceptar;

    [ObservableProperty]
    private Color _colorTituloPanel = Colors.White;

    /// <summary>true mientras hay una solicitud o un seguimiento en curso (bloquea doble toque y regreso).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FinalizarCommand))]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    private bool _procesando;

    /// <summary>
    /// Indica si el botón Finalizar está habilitado.
    /// Requiere ambos campos iguales y con un teléfono válido, un proveedor del backend cargado y ninguna recarga en curso.
    /// </summary>
    public bool PuedeFinalizar =>
        !Procesando
        && !MostrarPanel
        && _proveedor?.CodigoProveedor is not null
        && NumerosCoinciden
        && TiempoAireTelefono.Error(NumeroTelefono) is null;

    /// <summary>
    /// Id del proveedor recibido vía navegación Shell (como string).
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
    /// Monto recibido vía navegación Shell (como string).
    /// </summary>
    public string? MontoStr
    {
        get => MontoSeleccionado.ToString();
        set
        {
            if (decimal.TryParse(value, out var monto))
            {
                MontoSeleccionado = monto;
                OnPropertyChanged(nameof(MontoDisplay));
            }
        }
    }

    /// <summary>
    /// Carga el proveedor (código y apariencia) desde el catálogo del backend, que ya se tiene en memoria
    /// si el usuario pasó por la lista de proveedores.
    /// </summary>
    private async Task CargarProveedorAsync(int id)
    {
        ErrorCarga = string.Empty;
        try
        {
            var catalogo = await _tiempoAire.ObtenerProveedoresAsync().ConfigureAwait(true);
            var api = catalogo.FirstOrDefault(p => p.IdApp == id);
            if (api is null)
            {
                ErrorCarga = "Este proveedor no está disponible por el momento.";
                return;
            }

            _proveedor = TiempoAireData.DesdeBackend(api);
            NombreProveedor = _proveedor.DisplayText;
            ColorHeader = _proveedor.ColorTarjeta;
            BrushHeader = MiCachito.Mobile.Helpers.GradienteHelper.Crear(_proveedor.ColorTarjeta);
            LogoIcon = _proveedor.LogoIcon;
            TextColorHeader = Colors.White; // sobre el degradado oscuro siempre texto blanco
            Title = NombreProveedor;
            FinalizarCommand.NotifyCanExecuteChanged();
        }
        catch (ApiException ex)
        {
            ErrorCarga = string.IsNullOrWhiteSpace(ex.ServerMessage) ? "No se pudo cargar el proveedor." : ex.ServerMessage!;
        }
        catch (Exception)
        {
            ErrorCarga = "Sin conexión con el servidor. Revisa tu red e inténtalo de nuevo.";
        }
    }

    /// <summary>
    /// Se ejecuta automáticamente cuando cambia NumeroTelefono.
    /// Actualiza el estado de validación visual.
    /// </summary>
    partial void OnNumeroTelefonoChanged(string value)
    {
        ActualizarValidacion();
    }

    /// <summary>
    /// Se ejecuta automáticamente cuando cambia ConfirmarNumeroTelefono.
    /// Actualiza el estado de validación visual.
    /// </summary>
    partial void OnConfirmarNumeroTelefonoChanged(string value)
    {
        ActualizarValidacion();
    }

    /// <summary>
    /// Evalúa la coincidencia entre los dos campos y actualiza los flags visuales.
    /// Solo muestra validación cuando el segundo campo tiene contenido.
    /// </summary>
    private void ActualizarValidacion()
    {
        ErrorTelefono = string.Empty;

        // Solo validar si el campo de confirmación tiene algo escrito
        if (string.IsNullOrWhiteSpace(ConfirmarNumeroTelefono))
        {
            NumerosCoinciden = false;
            NumerosNoCoinciden = false;
            return;
        }

        var num1 = (NumeroTelefono ?? string.Empty).Trim();
        var num2 = ConfirmarNumeroTelefono.Trim();

        if (num1 == num2 && num1.Length >= 10)
        {
            NumerosCoinciden = true;
            NumerosNoCoinciden = false;
            ErrorTelefono = TiempoAireTelefono.Error(num1) ?? string.Empty;
        }
        else if (num1 != num2)
        {
            NumerosCoinciden = false;
            NumerosNoCoinciden = true;
        }
        else
        {
            // Coinciden pero no tienen 10 dígitos aún
            NumerosCoinciden = false;
            NumerosNoCoinciden = false;
        }
    }

    partial void OnNumerosCoincidenChanged(bool value) => FinalizarCommand.NotifyCanExecuteChanged();

    partial void OnMostrarPanelChanged(bool value) => FinalizarCommand.NotifyCanExecuteChanged();

    // ================================================================
    //  Recarga
    // ================================================================

    /// <summary>
    /// Botón Finalizar: solicita la recarga REAL y la sigue hasta un estado final. Con la misma intención
    /// (proveedor + monto + teléfono) la referencia de idempotencia se reutiliza, así que reintentar tras un fallo de
    /// red no duplica la recarga.
    /// </summary>
    [RelayCommand(CanExecute = nameof(PuedeFinalizar))]
    private async Task FinalizarAsync()
    {
        if (Procesando || _proveedor?.CodigoProveedor is not { } codigo)
        {
            return;
        }

        Procesando = true;
        _operacion = null;
        Mostrar(Modo.Procesando, "Procesando tu recarga", "No cierres esta pantalla. Esto puede tardar unos segundos.");
        var progreso = new Progress<RecargaApi>(ActualizarProgreso);
        try
        {
            var resultado = await _tiempoAire
                .RecargarAsync(codigo, MontoSeleccionado, NumeroTelefono, progreso)
                .ConfigureAwait(true);
            Aplicar(resultado);
        }
        catch (RecargaResultadoDesconocidoException ex)
        {
            Mostrar(Modo.SinConfirmar, "No pudimos confirmar tu recarga", ex.Message);
        }
        catch (ApiException ex)
        {
            RefrescarCredito(); // p. ej. sin_pagare / credito_agotado / credito_insuficiente: el backend decide, la app solo muestra su mensaje
            Mostrar(Modo.Rechazada, "No se pudo solicitar la recarga",
                string.IsNullOrWhiteSpace(ex.ServerMessage) ? "El servidor rechazó la solicitud." : ex.ServerMessage!);
        }
        catch (ArgumentException)
        {
            Mostrar(Modo.Rechazada, "Datos incompletos", "Revisa el proveedor, el monto y el número de teléfono.");
        }
        catch (Exception)
        {
            Mostrar(Modo.SinConfirmar, "No pudimos confirmar tu recarga",
                "Ocurrió un problema de conexión. Vuelve a intentarlo con los mismos datos: no se duplicará.");
        }
        finally
        {
            Procesando = false;
        }
    }

    /// <summary>Pide la recuperación de una recarga incierta y vuelve a seguir su estado.</summary>
    [RelayCommand]
    private async Task RecuperarAsync()
    {
        if (Procesando || _operacion is null || EstadosRecarga.Clasificar(_operacion.Estado, _operacion.EstadoFinal) != ResultadoRecarga.Verificando)
        {
            return;
        }

        Procesando = true;
        Mostrar(Modo.Procesando, "Verificando tu recarga", "Estamos consultando el resultado. No repitas la recarga.");
        var progreso = new Progress<RecargaApi>(ActualizarProgreso);
        try
        {
            var solicitud = await _tiempoAire.RecuperarAsync(_operacion.IdTransaccion).ConfigureAwait(true);
            var resultado = await _tiempoAire
                .SeguirAsync(solicitud, progreso, default, seguirSiIncierta: true)
                .ConfigureAwait(true);
            Aplicar(resultado);
        }
        catch (ApiException ex)
        {
            Mostrar(Modo.Verificando, "Verificando tu recarga",
                string.IsNullOrWhiteSpace(ex.ServerMessage) ? "No se pudo pedir la verificación. Inténtalo de nuevo." : ex.ServerMessage!);
        }
        catch (Exception)
        {
            Mostrar(Modo.Verificando, "Verificando tu recarga", "Sin conexión con el servidor. Inténtalo de nuevo; la recarga no se duplicará.");
        }
        finally
        {
            Procesando = false;
        }
    }

    /// <summary>Consulta de nuevo el estado de la operación en seguimiento (no crea nada).</summary>
    [RelayCommand]
    private async Task ConsultarAsync()
    {
        if (Procesando || _operacion is null)
        {
            return;
        }

        Procesando = true;
        Mostrar(Modo.Procesando, "Consultando tu recarga", "Un momento…");
        var progreso = new Progress<RecargaApi>(ActualizarProgreso);
        try
        {
            var actual = await _tiempoAire.ConsultarAsync(_operacion.IdTransaccion).ConfigureAwait(true);
            var resultado = await _tiempoAire.SeguirAsync(actual, progreso).ConfigureAwait(true);
            Aplicar(resultado);
        }
        catch (Exception)
        {
            Aplicar(new ResultadoRecargaApp { Recarga = _operacion });
        }
        finally
        {
            Procesando = false;
        }
    }

    /// <summary>Reintenta tras un resultado sin confirmar: misma intención, misma referencia.</summary>
    [RelayCommand]
    private Task ReintentarAsync()
    {
        CerrarPanelInterno();
        return FinalizarAsync();
    }

    /// <summary>
    /// Aceptar: cierra el panel. Si la recarga ya tiene un estado final, vuelve a la lista de proveedores;
    /// si hubo un rechazo o un problema, se queda para corregir los datos.
    /// </summary>
    [RelayCommand]
    private async Task AceptarAsync()
    {
        bool termino = _modo is Modo.Exitosa or Modo.NoCompletada or Modo.Reembolsada or Modo.Desconocido;
        CerrarPanelInterno();
        if (termino && Shell.Current is not null)
        {
            await Shell.Current.GoToAsync("../../../TiempoAirePage");
        }
    }

    [RelayCommand]
    private async Task ReintentarCargaAsync()
    {
        if (_idSolicitado > 0)
        {
            await CargarProveedorAsync(_idSolicitado);
        }
    }

    /// <summary>
    /// Retrocede a la pantalla anterior (montos del proveedor). No se puede salir mientras hay una recarga en curso.
    /// </summary>
    [RelayCommand(CanExecute = nameof(PuedeRetroceder))]
    private Task GoBackAsync()
    {
        if (Shell.Current is not null)
        {
            return Shell.Current.GoToAsync("..");
        }

        return Task.CompletedTask;
    }

    private bool PuedeRetroceder() => !Procesando;

    // ================================================================
    //  Presentación del estado
    // ================================================================

    private void ActualizarProgreso(RecargaApi r)
    {
        _operacion = r;
        // Mientras el backend no confirme, solo se informa que sigue en proceso (nunca éxito anticipado).
        var clase = EstadosRecarga.Clasificar(r.Estado, r.EstadoFinal);
        if (clase == ResultadoRecarga.Procesando)
        {
            Mostrar(Modo.Procesando, "Procesando tu recarga", string.IsNullOrWhiteSpace(r.Mensaje) ? "Tu recarga se está procesando." : r.Mensaje!);
        }
    }

    /// <summary>Ticket 1-26: tras una recarga (o su rechazo por crédito) se vuelve a leer el crédito del backend.</summary>
    private async void RefrescarCredito()
    {
        if (_credito is null)
        {
            return;
        }

        try
        {
            await _credito.ActualizarAsync().ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Sin conexión: se conserva la última lectura; la pantalla de Tiempo Aire la refresca al aparecer.
        }
    }

    private void Aplicar(ResultadoRecargaApp r)
    {
        RefrescarCredito();
        _operacion = r.Recarga;
        string detalle = DetalleDe(r.Recarga);
        string anterior = r.EraOperacionAnterior
            ? "Esta recarga ya se había registrado antes con los mismos datos; no se creó una nueva. "
            : string.Empty;

        switch (r.Estado)
        {
            case ResultadoRecarga.Exitosa:
                Mostrar(Modo.Exitosa, "Recarga exitosa", anterior + r.Mensaje, detalle);
                break;
            case ResultadoRecarga.NoCompletada:
                Mostrar(Modo.NoCompletada, "No se pudo completar la recarga", anterior + r.Mensaje, detalle);
                break;
            case ResultadoRecarga.Reembolsada:
                Mostrar(Modo.Reembolsada, "Recarga reembolsada", anterior + r.Mensaje, detalle);
                break;
            case ResultadoRecarga.Verificando:
                Mostrar(Modo.Verificando, "Verificando tu recarga", r.Mensaje, detalle);
                break;
            case ResultadoRecarga.Procesando:
                Mostrar(Modo.EnSeguimiento, "Tu recarga sigue en proceso", r.Mensaje + " Puedes consultar de nuevo en unos segundos; no la repitas.", detalle);
                break;
            default:
                Mostrar(Modo.Desconocido, "Estado no disponible", r.Mensaje, detalle);
                break;
        }
    }

    private static string DetalleDe(RecargaApi r)
    {
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(r.Destino))
        {
            partes.Add($"Número: {r.Destino}");
        }

        if (r.Monto > 0)
        {
            partes.Add($"Monto: ${r.Monto:0.00}");
        }

        if (!string.IsNullOrWhiteSpace(r.Folio))
        {
            partes.Add($"Folio: {r.Folio}");
        }

        return string.Join("\n", partes);
    }

    private void Mostrar(Modo modo, string titulo, string mensaje, string detalle = "")
    {
        _modo = modo;
        TituloPanel = titulo;
        MensajePanel = mensaje;
        DetallePanel = detalle;
        MostrarIndicador = modo == Modo.Procesando;
        PuedeRecuperar = modo == Modo.Verificando;
        PuedeConsultar = modo is Modo.Verificando or Modo.EnSeguimiento;
        PuedeReintentar = modo == Modo.SinConfirmar;
        PuedeAceptar = modo != Modo.Procesando;
        ColorTituloPanel = ColorDe(modo);
        MostrarPanel = true;
    }

    private void CerrarPanelInterno()
    {
        _modo = Modo.Ninguno;
        MostrarPanel = false;
        MostrarIndicador = false;
        PuedeRecuperar = PuedeConsultar = PuedeReintentar = PuedeAceptar = false;
    }

    private static Color ColorDe(Modo modo)
    {
        string clave = modo switch
        {
            Modo.Exitosa => "McSuccess",
            Modo.NoCompletada or Modo.Rechazada or Modo.Reembolsada => "McError",
            _ => "McTextDark",
        };
        if (Application.Current?.Resources.TryGetValue(clave, out var valor) == true && valor is Color color)
        {
            return color;
        }

        return Colors.White;
    }
}
