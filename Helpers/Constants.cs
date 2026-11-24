namespace MiCachito.Mobile.Helpers;

/// <summary>
/// Constantes generales de la aplicación.
/// Centraliza valores que no son configuración de entorno ni claves de almacenamiento.
/// </summary>
public static class Constants
{
    /// <summary>
    /// Content-Type utilizado en las peticiones con cuerpo JSON.
    /// </summary>
    public const string JsonContentType = "application/json";

    /// <summary>
    /// Esquema de autenticación Bearer.
    /// </summary>
    public const string BearerScheme = "Bearer";

    /// <summary>
    /// Cabecera de idempotencia (ticket 2-23): un UUID por intención de guardado de una
    /// venta/devolución. Un reintento con la MISMA clave no repite la operación.
    /// </summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";
}
