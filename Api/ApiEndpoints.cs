namespace MiCachito.Mobile.Api;

/// <summary>
/// Rutas relativas del backend (sin la URL base, que vive en AppSettings).
/// Se agrupan por dominio para crecer ordenadamente (Ventas, Premios, Devoluciones, Reportes...).
/// </summary>
public static class ApiEndpoints
{
    /// <summary>
    /// Autenticación MOBILE (Fase 1): expendios contra billeteros_expendios
    /// + mobile_sesiones. Únicos endpoints de auth que usa la app.
    /// Contrato en docs/backend-integracion.md §3.
    /// </summary>
    public static class MobileAuth
    {
        public const string Login = "api/mobile/auth/login";
        public const string Verify = "api/mobile/auth/verify";
        public const string Logout = "api/mobile/auth/logout";
        public const string Sesiones = "api/mobile/auth/sesiones";
        public const string RevocarSesion = "api/mobile/auth/sesiones/revocar";
    }

    /// <summary>
    /// Expendios MOBILE: conjunto de expendios del billetero autenticado +
    /// Permisos de Venta compartidos a nivel billetero (2026-09-16).
    /// </summary>
    public static class MobileExpendios
    {
        /// <summary>GET: lista del conjunto + estado compartido de permisos.</summary>
        public const string Expendios = "api/mobile/expendios";

        /// <summary>PUT: actualizar permisos del propio billetero vía un
        /// expendio del conjunto. {0} = id_expendio.</summary>
        public const string Permisos = "api/mobile/expendios/{0}/permisos";
    }

    /// <summary>
    /// Tickets de Venta MOBILE (Gestión, mockups 5.x): historial y detalle
    /// de las VENTAS REALES del billetero de la sesión (misma tabla que
    /// POST ventas/crear). Scope siempre al id_billetero de la sesión.
    /// </summary>
    public static class MobileVentasHistorial
    {
        /// <summary>GET: historial de ventas (todas, cualquier estatus — D5).</summary>
        public const string Historial = "api/mobile/ventas";

        /// <summary>GET: detalle de una venta. {0} = id_venta.</summary>
        public const string Detalle = "api/mobile/ventas/{0}";

        /// <summary>
        /// GET: detalle de una recarga de Tiempo Aire (ventas_electronicas, otra
        /// secuencia de id que ventas). {0} = ventas_electronicas.id_venta.
        /// </summary>
        public const string DetalleElectronica = "api/mobile/ventas/electronicas/{0}";
    }

    /// <summary>
    /// Operaciones idempotentes MOBILE (ticket 2-23): resultado de una venta/devolución
    /// por su <c>Idempotency-Key</c>. Scope siempre al billetero de la sesión.
    /// </summary>
    public static class MobileOperaciones
    {
        /// <summary>GET: estado y resultado de una operación. {0} = clave (UUID).</summary>
        public const string Operacion = "api/mobile/ventas/operacion/{0}";
    }

    /// <summary>
    /// Tiempo Aire MOBILE (E6.9): catálogo y recargas reales con TAECEL. El billetero sale
    /// siempre de la sesión; la app nunca envía el id del billetero.
    /// </summary>
    public static class MobileTiempoAire
    {
        /// <summary>GET: proveedores con sus montos (id_app = id local de las tarjetas).</summary>
        public const string Proveedores = "api/mobile/tiempo-aire/proveedores";

        /// <summary>POST: solicitar una recarga. GET: historial propio (limite, antes_id, estado).</summary>
        public const string Recargas = "api/mobile/tiempo-aire/recargas";

        /// <summary>GET: estado de una recarga propia. {0} = id_transaccion.</summary>
        public const string Recarga = "api/mobile/tiempo-aire/recargas/{0}";

        /// <summary>POST: pedir la recuperación de una recarga incierta. {0} = id_transaccion.</summary>
        public const string Recuperar = "api/mobile/tiempo-aire/recargas/{0}/recuperar";
    }

    /// <summary>
    /// Premios y Reintegros MOBILE (Gestión, mockups 3.x): histórico y
    /// detalle de los boletos ACEPTADOS por escaneo (D1: sin "NO TIENE
    /// PREMIO"), folio servidor PYR-YYYYMMDD-NNNN (D3), detalle agrupado
    /// por sorteo (D2). Scope siempre al id_billetero de la sesión.
    /// </summary>
    public static class MobilePremiosReintegros
    {
        /// <summary>GET: histórico de movimientos (fecha descendente).</summary>
        public const string Historial = "api/mobile/premios-reintegros";

        /// <summary>POST: guardar la captura en curso (folio del backend).</summary>
        public const string Guardar = "api/mobile/premios-reintegros";

        /// <summary>GET: detalle agrupado por sorteo. {0} = id_movimiento.</summary>
        public const string Detalle = "api/mobile/premios-reintegros/{0}";

        /// <summary>POST: latido de la captura en curso (Caja la ve en amarillo «Captura»).</summary>
        public const string EnCaptura = "api/mobile/premios-reintegros/en-captura";

        /// <summary>POST: la captura en curso se descartó (quita el aviso de Caja).</summary>
        public const string EnCapturaCancelar = "api/mobile/premios-reintegros/en-captura/cancelar";
    }
}