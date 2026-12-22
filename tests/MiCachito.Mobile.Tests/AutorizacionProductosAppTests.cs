using System.Text.Json;
using MiCachito.Mobile.Api;
using MiCachito.Mobile.Models.Entities;
using MiCachito.Mobile.Models.Responses;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Ticket 1-26 (Parte III): la autorización de Contabilidad CEDIS llega como autoriza_*; la APP la usa para bloquear
/// el interruptor. Sin el campo (backend anterior) se asume autorizado: el backend sigue siendo quien decide.
/// </summary>
public class AutorizacionProductosAppTests
{
    [Fact]
    public void LeeLasBanderasDeAutorizacionDelBackend()
    {
        const string json = """
        { "id_billetero": 7, "tiene_tiempo_aire": 0, "tiene_prod_digitales": 1, "tiene_lotenal": 1,
          "autoriza_tiempo_aire": 0, "autoriza_prod_digitales": 1, "autoriza_lotenal": 1 }
        """;
        var b = JsonSerializer.Deserialize<BilleteroMobile>(json, ApiJsonOptions.Default)!;
        Assert.Equal(0, b.AutorizaTiempoAire);
        Assert.Equal(1, b.AutorizaProdDigitales);
        Assert.Equal(1, b.AutorizaLotenal);
        Assert.Equal(0, b.TieneTiempoAire);
    }

    [Fact]
    public void SinLasBanderasSeAsumeAutorizadoYElBackendDecide()
    {
        var b = JsonSerializer.Deserialize<BilleteroMobile>("""{ "id_billetero": 7, "tiene_tiempo_aire": 1 }""", ApiJsonOptions.Default)!;
        Assert.Null(b.AutorizaTiempoAire);
        Assert.NotEqual(0, b.AutorizaTiempoAire); // la VM bloquea solo cuando es exactamente 0
    }

    [Fact]
    public void ElCreditoTraeElAbonado()
    {
        var c = JsonSerializer.Deserialize<CreditoTaeApi>("""{ "autorizado": 5000, "abonado": 750.5, "adeudo": 4249.5 }""")!;
        Assert.Equal(750.5m, c.Abonado);
    }

    [Fact]
    public void ElCreditoTraeElAvisoDeVencimientoYElPagareVencido()
    {
        var aviso = JsonSerializer.Deserialize<CreditoTaeApi>("""{ "estado": "disponible", "aviso_vencimiento": "Tu pagaré vence en 3 días (2026-12-30).", "proximo_vencimiento": "2026-12-30", "pagare_vencido": false }""")!;
        Assert.Equal("2026-12-30", aviso.ProximoVencimiento);
        Assert.Contains("vence en 3 días", aviso.AvisoVencimiento);
        Assert.False(aviso.PagareVencido);

        var vencido = JsonSerializer.Deserialize<CreditoTaeApi>("""{ "estado": "sin_pagare", "mensaje": "Tu pagaré de Tiempo Aire venció.", "pagare_vencido": true, "adeudo": 800 }""")!;
        Assert.True(vencido.PagareVencido);
        Assert.Equal(800m, vencido.Adeudo);
    }

    [Fact]
    public void ElSaldoDelEncabezadoEsElDisponibleDelBackendYNuncaUnaCifraInventada()
    {
        Assert.Equal("$0.00", MiCachito.Mobile.Services.CreditoTaeService.SaldoTexto(null));
        var c = JsonSerializer.Deserialize<CreditoTaeApi>("""{ "autorizado": 1000, "consumido": 0, "disponible": 1000 }""")!;
        Assert.Equal("$1,000.00", MiCachito.Mobile.Services.CreditoTaeService.SaldoTexto(c));
        var tras = JsonSerializer.Deserialize<CreditoTaeApi>("""{ "autorizado": 1000, "consumido": 300, "abonado": 100, "disponible": 800 }""")!;
        Assert.Equal("$800.00", MiCachito.Mobile.Services.CreditoTaeService.SaldoTexto(tras));
    }
}
