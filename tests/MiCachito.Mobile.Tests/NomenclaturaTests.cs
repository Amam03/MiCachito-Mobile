using Xunit;
using MiCachito.Mobile.Helpers;

namespace MiCachito.Mobile.Tests;

public class NomenclaturaTests
{
    [Theory]
    [InlineData("CEDIS Puebla", "Almacén Puebla")]
    [InlineData("Almacén CEDIS Puebla", "Almacén Puebla")]
    [InlineData("Puebla", "Puebla")]
    [InlineData("soporte@cedis.mx", "soporte@cedis.mx")]
    [InlineData(null, "")]
    public void Presenta_el_nombre_visible_sin_duplicar(string? original, string esperado) =>
        Assert.Equal(esperado, Nomenclatura.Presentar(original));
}
