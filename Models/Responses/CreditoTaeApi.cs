using System.Text.Json.Serialization;

namespace MiCachito.Mobile.Models.Responses;

/// <summary>
/// Respuesta de GET api/mobile/tiempo-aire/credito (Ticket 1-26). TODAS las cifras las calcula el backend;
/// la app solo las presenta (no calcula crédito).
/// </summary>
public sealed class CreditoTaeApi
{
    [JsonPropertyName("servicio_habilitado")]
    public bool ServicioHabilitado { get; set; }

    /// <summary>disponible | sin_pagare | credito_agotado | servicio_deshabilitado.</summary>
    [JsonPropertyName("estado")]
    public string? Estado { get; set; }

    [JsonPropertyName("mensaje")]
    public string? Mensaje { get; set; }

    [JsonPropertyName("autorizado")]
    public decimal Autorizado { get; set; }

    [JsonPropertyName("consumido")]
    public decimal Consumido { get; set; }

    [JsonPropertyName("reservado")]
    public decimal Reservado { get; set; }

    [JsonPropertyName("disponible")]
    public decimal Disponible { get; set; }

    [JsonPropertyName("adeudo")]
    public decimal Adeudo { get; set; }

    [JsonPropertyName("pagares_vigentes")]
    public int PagaresVigentes { get; set; }
}
