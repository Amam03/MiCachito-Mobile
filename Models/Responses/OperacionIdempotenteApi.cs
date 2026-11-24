using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiCachito.Mobile.Models.Responses;

/// <summary>
/// Estado de una operación identificada por su <c>Idempotency-Key</c>
/// (ticket 2-23): GET api/mobile/ventas/operacion/{clave}.
///
/// <see cref="Estado"/>: "en_proceso" (el servidor aún trabaja: volver a
/// consultar), "completada" (ya se guardó: <see cref="Respuesta"/> trae la
/// respuesta ORIGINAL del POST) o "fallida" (no se aplicó ningún cambio).
/// Un 404 con "esa clave" indica que la solicitud nunca llegó al servidor.
/// </summary>
public sealed class OperacionIdempotenteApi
{
    [JsonPropertyName("clave")]
    public string Clave { get; set; } = string.Empty;

    [JsonPropertyName("estado")]
    public string Estado { get; set; } = string.Empty;

    /// <summary>true si el servidor la consideró interrumpida (nunca se confirmó).</summary>
    [JsonPropertyName("interrumpida")]
    public bool Interrumpida { get; set; }

    [JsonPropertyName("http_status")]
    public int? HttpStatus { get; set; }

    [JsonPropertyName("tipo_recurso")]
    public string? TipoRecurso { get; set; }

    [JsonPropertyName("id_recurso")]
    public long? IdRecurso { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    /// <summary>Respuesta original del POST (envelope {success, data, message}) cuando la operación se completó.</summary>
    [JsonPropertyName("respuesta")]
    public JsonElement? Respuesta { get; set; }
}
