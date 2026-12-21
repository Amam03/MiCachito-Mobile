using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Responses;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>Ticket 1-26: la app muestra el crédito TAE que informa el backend; no hay saldo fijo ni cálculo local.</summary>
public class CreditoTaeServiceTests
{
    private const string Json = """
    { "servicio_habilitado": true, "estado": "disponible", "mensaje": "", "autorizado": 5000, "consumido": 300,
      "reservado": 100, "disponible": 4600, "adeudo": 5000, "pagares_vigentes": 1 }
    """;

    private sealed class ApiFalsa : IApiClient
    {
        private readonly string _json;
        public int Llamadas;
        public string? Ruta;
        public ApiFalsa(string json) => _json = json;
        public Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken = default)
        {
            Llamadas++;
            Ruta = path;
            return Task.FromResult(JsonSerializer.Deserialize<T>(_json));
        }
        public Task<T?> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> PostAsync<T>(string path, object? body, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> PutAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task PresentaLasCifrasDelBackendSinRecalcular()
    {
        var api = new ApiFalsa(Json);
        var svc = new CreditoTaeService(api);
        Assert.Null(svc.Ultimo);

        CreditoTaeApi? c = await svc.ActualizarAsync();

        Assert.Equal("api/mobile/tiempo-aire/credito", api.Ruta);
        Assert.Equal((5000m, 300m, 100m, 4600m, 5000m), (c!.Autorizado, c.Consumido, c.Reservado, c.Disponible, c.Adeudo));
        Assert.Same(c, svc.Ultimo);
        Assert.True(CreditoTaeService.PuedeRecargar(c));
    }

    [Fact]
    public async Task NotificaElCambioYLimpiaAlCerrarSesion()
    {
        var svc = new CreditoTaeService(new ApiFalsa(Json));
        var avisos = new List<CreditoTaeApi?>();
        svc.Cambio += avisos.Add;

        await svc.ActualizarAsync();
        svc.Limpiar();

        Assert.Equal(2, avisos.Count);
        Assert.NotNull(avisos[0]);
        Assert.Null(avisos[1]);
        Assert.Null(svc.Ultimo);
    }

    [Theory]
    [InlineData("sin_pagare", "pagaré")]
    [InlineData("credito_agotado", "agotado")]
    [InlineData("servicio_deshabilitado", "no está habilitado")]
    public void CadaEstadoSinCreditoTieneMensajeYBloqueaLaRecarga(string estado, string fragmento)
    {
        var c = new CreditoTaeApi { Estado = estado };
        Assert.False(CreditoTaeService.PuedeRecargar(c));
        Assert.Contains(fragmento, CreditoTaeService.MensajeDe(c));
    }

    [Fact]
    public void ElMensajeDelBackendTienePrioridad()
    {
        var c = new CreditoTaeApi { Estado = "sin_pagare", Mensaje = "Mensaje del servidor" };
        Assert.Equal("Mensaje del servidor", CreditoTaeService.MensajeDe(c));
        Assert.Equal(string.Empty, CreditoTaeService.MensajeDe(null));
    }
}
