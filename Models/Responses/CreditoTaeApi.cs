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

    /// <summary>Aviso del backend cuando el pagaré vigente está por vencer (la app solo lo muestra; no bloquea).</summary>
    [JsonPropertyName("aviso_vencimiento")]
    public string? AvisoVencimiento { get; set; }

    [JsonPropertyName("proximo_vencimiento")]
    public string? ProximoVencimiento { get; set; }

    /// <summary>true si el pagaré venció y ya no otorga crédito (la deuda sigue vigente).</summary>
    [JsonPropertyName("pagare_vencido")]
    public bool PagareVencido { get; set; }

    [JsonPropertyName("autorizado")]
    public decimal Autorizado { get; set; }

    [JsonPropertyName("consumido")]
    public decimal Consumido { get; set; }

    /// <summary>Abonos aplicados: recuperan crédito por su importe total aunque la deuda no se liquide.</summary>
    [JsonPropertyName("abonado")]
    public decimal Abonado { get; set; }

    [JsonPropertyName("reservado")]
    public decimal Reservado { get; set; }

    [JsonPropertyName("disponible")]
    public decimal Disponible { get; set; }

    [JsonPropertyName("adeudo")]
    public decimal Adeudo { get; set; }

    [JsonPropertyName("pagares_vigentes")]
    public int PagaresVigentes { get; set; }
}
