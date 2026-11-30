using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Entities;
using MiCachito.Mobile.Services;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Ticket 8-23: el billetero elige Depósito (se guarda «efectivo») o Transferencia en Gestión → Depósitos;
/// el tipo viaja al backend y se muestra en el historial. El billetero NUNCA se envía (lo toma el backend de la sesión).
/// </summary>
public class DepositoTipoTests
{
    private sealed class ApiFalsa : IApiClient
    {
        public string? Ruta { get; private set; }
        public JsonElement Cuerpo { get; private set; }

        public Task<T?> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default)
        {
            Ruta = path;
            Cuerpo = JsonSerializer.SerializeToElement(body);
            object respuesta = new DepositoCreadoApi { IdDeposito = 1, FolioDeposito = "DEP-1", Estatus = "pendiente" };
            return Task.FromResult((T?)respuesta);
        }

        public Task<T?> PostAsync<T>(string path, object? body, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default)
            => PostAsync<T>(path, body, cancellationToken);

        public Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<T?> PutAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static async Task<JsonElement> Registrar(string? tipo)
    {
        var api = new ApiFalsa();
        var svc = new DepositoService(api);
        if (tipo is null)
        {
            await svc.RegistrarDepositoAsync(1, "2026-11-27", "10:30", 150.5m, "REF1", "Sorteo Mayor");
        }
        else
        {
            await svc.RegistrarDepositoAsync(1, "2026-11-27", "10:30", 150.5m, "REF1", "Sorteo Mayor", tipo);
        }
        Assert.Equal("api/mobile/depositos", api.Ruta);
        return api.Cuerpo;
    }

    [Theory]
    [InlineData(TipoDepositoMobile.Deposito, "efectivo")]
    [InlineData(TipoDepositoMobile.Transferencia, "transferencia")]
    [InlineData("cheque", "transferencia")]
    [InlineData("", "transferencia")]
    public async Task EnviaElTipoNormalizado(string tipo, string esperado)
    {
        JsonElement cuerpo = await Registrar(tipo);
        Assert.Equal(esperado, cuerpo.GetProperty("tipo_deposito").GetString());
    }

    [Fact]
    public async Task SinTipoExplicitoEnviaTransferenciaYNoEnviaBilletero()
    {
        JsonElement cuerpo = await Registrar(null);
        Assert.Equal("transferencia", cuerpo.GetProperty("tipo_deposito").GetString());
        Assert.False(cuerpo.TryGetProperty("id_billetero", out _));
        Assert.Equal(150.5m, cuerpo.GetProperty("monto").GetDecimal());
    }

    [Theory]
    [InlineData("efectivo", "Depósito")]
    [InlineData("transferencia", "Transferencia")]
    [InlineData("cheque", "Cheque")]
    [InlineData(null, "Transferencia")]
    public void ElHistorialMuestraElTipo(string? tipo, string texto)
    {
        Assert.Equal(texto, TipoDepositoMobile.Etiqueta(tipo));
    }

    [Fact]
    public void ElHistorialLeeElTipoDelBackendYRegistrosAnterioresSonTransferencia()
    {
        var conTipo = JsonSerializer.Deserialize<DepositoApi>("{\"id_deposito\":5,\"folio_deposito\":\"DEP-5\",\"tipo_deposito\":\"efectivo\",\"estatus\":\"validado\"}")!;
        Assert.Equal("Depósito", conTipo.TipoTexto);
        var sinTipo = JsonSerializer.Deserialize<DepositoApi>("{\"id_deposito\":6,\"folio_deposito\":\"DEP-6\",\"estatus\":\"pendiente\"}")!;
        Assert.Equal("Transferencia", sinTipo.TipoTexto);
        Assert.True(sinTipo.Pendiente);
    }
}
