using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

// RF-TRA-11: la captura de la cédula muestra nombres legibles, no los códigos de la base.
public class EtiquetasCapturaPruebas
{
    [Theory]
    [InlineData("bueno", "Bueno")]
    [InlineData("regular", "Regular")]
    [InlineData("malo", "Malo")]
    [InlineData("Bueno", "Bueno")]
    [InlineData("excelente", "Excelente")]
    public void Conservacion(string clave, string nombre) => Assert.Equal(nombre, EtiquetasCaptura.Conservacion(clave));

    [Theory]
    [InlineData("obra_negra", "Obra negra")]
    [InlineData("terminada", "Terminada")]
    [InlineData("Completa", "Completa")]
    public void Terminacion(string clave, string nombre) => Assert.Equal(nombre, EtiquetasCaptura.Terminacion(clave));

    [Theory]
    [InlineData("topografia", "pendiente fuerte", "Topografía: pendiente fuerte")]
    [InlineData("esquina", "comercial", "Esquina: comercial")]
    [InlineData("frente", "menor a 7 m", "Frente: menor a 7 m")]
    [InlineData("otra_causa", "x", "Otra causa: x")]
    public void Coeficiente(string causa, string clave, string nombre) => Assert.Equal(nombre, EtiquetasCaptura.Coeficiente(causa, clave));

    [Fact]
    public void LosValoresViejosSeAgreganAlFinalSinRepetir()
    {
        var o = EtiquetasCaptura.ConCapturados(EtiquetasCaptura.Terminaciones, ["obra_negra", "Completa", "Completa", ""]);
        Assert.Equal(["terminada", "obra_negra", "Completa"], o.Select(x => x.Clave).ToArray());
        Assert.Equal("Completa", o[^1].Nombre);
    }
}
