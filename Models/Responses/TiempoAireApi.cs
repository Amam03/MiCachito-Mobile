using System.Text.Json.Serialization;

namespace MiCachito.Mobile.Models.Responses;

/// <summary>
/// Proveedor de Tiempo Aire tal como lo devuelve GET api/mobile/tiempo-aire/proveedores
/// (E6.9). <see cref="IdApp"/> conserva el id local 1..34 con el que la app etiqueta sus
/// tarjetas (colores y logos de Data/TiempoAireData); <see cref="CodigoProveedor"/> es el
/// identificador que se envía al solicitar una recarga.
/// </summary>
public sealed class ProveedorTiempoAireApi
{
    [JsonPropertyName("id_proveedor")]
    public int IdProveedor { get; set; }

    [JsonPropertyName("id_app")]
    public int IdApp { get; set; }

    [JsonPropertyName("nombre_proveedor")]
    public string NombreProveedor { get; set; } = string.Empty;

    [JsonPropertyName("subproducto")]
    public string? Subproducto { get; set; }

    [JsonPropertyName("codigo_proveedor")]
    public string CodigoProveedor { get; set; } = string.Empty;

    /// <summary>Catálogo local completo de montos del proveedor (contrato existente; incluye montos que TAECEL no puede procesar).</summary>
    [JsonPropertyName("montos")]
    public List<decimal> Montos { get; set; } = new();

    /// <summary>
    /// Subconjunto de <see cref="Montos"/> que TAECEL puede procesar hoy (equivalencia aprobada y vigente: el mismo criterio con el que
    /// el backend crea una recarga). Null si el backend no lo informó (versión anterior o no pudo determinarse).
    /// </summary>
    [JsonPropertyName("montos_vendibles")]
    public List<decimal>? MontosVendibles { get; set; }
}

/// <summary>
/// Cuerpo de POST api/mobile/tiempo-aire/recargas (campos exactos del backend).
/// </summary>
public sealed class SolicitudRecargaApi
{
    [JsonPropertyName("codigo_proveedor")]
    public string CodigoProveedor { get; set; } = string.Empty;

    [JsonPropertyName("monto")]
    public decimal Monto { get; set; }

    [JsonPropertyName("telefono")]
    public string Telefono { get; set; } = string.Empty;

    [JsonPropertyName("referencia_idempotencia")]
    public string ReferenciaIdempotencia { get; set; } = string.Empty;
}

/// <summary>
/// Operación de recarga (data de POST/GET recargas y de POST recargas/{id}/recuperar).
/// <see cref="Estado"/> toma los valores del backend: reservada, enviando, solicitada, pendiente,
/// exitosa, fallida, reembolsada, rechazada, no_enviada, incierta, conciliada_exitosa,
/// conciliada_fallida. <see cref="EstadoFinal"/> lo decide SIEMPRE el backend.
/// </summary>
public sealed class RecargaApi
{
    [JsonPropertyName("id_transaccion")]
    public long IdTransaccion { get; set; }

    [JsonPropertyName("estado")]
    public string Estado { get; set; } = string.Empty;

    [JsonPropertyName("estado_final")]
    public bool EstadoFinal { get; set; }

    [JsonPropertyName("mensaje")]
    public string? Mensaje { get; set; }

    [JsonPropertyName("monto")]
    public decimal Monto { get; set; }

    /// <summary>Teléfono enmascarado por el backend (p. ej. ******1284).</summary>
    [JsonPropertyName("destino")]
    public string? Destino { get; set; }

    [JsonPropertyName("codigo_proveedor")]
    public string? CodigoProveedor { get; set; }

    [JsonPropertyName("fecha")]
    public string? Fecha { get; set; }

    [JsonPropertyName("hora")]
    public string? Hora { get; set; }

    [JsonPropertyName("folio")]
    public string? Folio { get; set; }

    [JsonPropertyName("id_venta")]
    public long? IdVenta { get; set; }

    /// <summary>Solo en POST recargas: "creada" o "existente" (misma referencia ya registrada).</summary>
    [JsonPropertyName("creacion")]
    public string? Creacion { get; set; }

    /// <summary>Solo en POST recuperar: solicitada | ya_solicitada | en_proceso | no_aplica | no_disponible.</summary>
    [JsonPropertyName("recuperacion")]
    public string? Recuperacion { get; set; }
}

/// <summary>Data de GET api/mobile/tiempo-aire/recargas (historial propio, cursor antes_id).</summary>
public sealed class HistorialRecargasApi
{
    [JsonPropertyName("items")]
    public List<RecargaApi> Items { get; set; } = new();

    [JsonPropertyName("limite")]
    public int Limite { get; set; }

    [JsonPropertyName("siguiente_antes_id")]
    public long? SiguienteAntesId { get; set; }
}
