using MiCachito.Mobile.Services.Scanning;
using Xunit;

namespace MiCachito.Mobile.Tests;

/// <summary>
/// Ticket 14-23: la devolución Mobile respeta la presentación elegida (cachito 1, tira 5, serie 20) con la misma regla
/// que Desktop (vigesimo_reconstructor.py) y el backend (expandirItemsPorPresentacion).
/// </summary>
public class PresentacionDevolucionTests
{
    [Theory]
    [InlineData(20, 20, 1, 20)]   // serie: se escanea el vigésimo 20 -> 1..20
    [InlineData(1, 5, 1, 5)]      // tira desde el 1 (caso Gordito) -> 1..5
    [InlineData(16, 5, 16, 20)]   // última tira posible
    [InlineData(7, 1, 7, 7)]      // cachito
    public void RangoValido(int vigesimo, int cantidad, int inicio, int fin)
    {
        var (i, f, error) = PresentacionDevolucion.Rango(vigesimo, cantidad);
        Assert.Null(error);
        Assert.Equal(inicio, i);
        Assert.Equal(fin, f);
        Assert.Equal(cantidad, f - i + 1);
    }

    [Theory]
    [InlineData(5, 20)]    // serie sin escanear el 20
    [InlineData(17, 5)]    // tira que pasaría de 20
    [InlineData(null, 5)]  // sin vigésimo no se arma la tira
    [InlineData(3, 4)]     // cantidad inexistente
    public void RangoInvalidoDaMensaje(int? vigesimo, int cantidad)
    {
        var (_, _, error) = PresentacionDevolucion.Rango(vigesimo, cantidad);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void DetectaPresentacionesEncimadas()
    {
        Assert.True(PresentacionDevolucion.SeEnciman(1, 5, 5, 5));    // tira 1-5 y cachito 5
        Assert.True(PresentacionDevolucion.SeEnciman(1, 20, 6, 10));  // serie y tira
        Assert.False(PresentacionDevolucion.SeEnciman(1, 5, 6, 10));  // dos tiras distintas
    }
}
