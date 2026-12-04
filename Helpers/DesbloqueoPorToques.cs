namespace MiCachito.Mobile.Helpers;

/// <summary>
/// Gesto discreto para habilitar el panel de configuración del servidor en el Login:
/// <see cref="ToquesRequeridos"/> toques consecutivos (cada uno a menos de
/// <see cref="VentanaEntreToques"/> del anterior). Lógica pura (sin MAUI): el reloj se inyecta.
///
/// Es una barrera de discreción, NO autenticación: la protección real contra destinos no deseados
/// son las reglas de <see cref="ServidorUrl"/> (HTTPS obligatorio para direcciones públicas).
/// </summary>
public sealed class DesbloqueoPorToques
{
    public const int ToquesRequeridos = 7;
    public static readonly TimeSpan VentanaEntreToques = TimeSpan.FromSeconds(2);

    private int _cuenta;
    private DateTime? _ultimo;

    /// <summary>Registra un toque; devuelve true cuando se completa el gesto (y reinicia la cuenta).</summary>
    public bool RegistrarToque(DateTime ahora)
    {
        if (_ultimo is not null && ahora - _ultimo.Value > VentanaEntreToques)
        {
            _cuenta = 0;
        }

        _ultimo = ahora;
        _cuenta++;

        if (_cuenta >= ToquesRequeridos)
        {
            _cuenta = 0;
            _ultimo = null;
            return true;
        }

        return false;
    }
}
