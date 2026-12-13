using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

public class ConsultasPruebas
{
    [Theory]
    [InlineData("  ¿Qué necesito?  ", "¿Qué necesito?")]
    [InlineData("ok", "ok")]
    public void ElTextoSeRecortaYSeAcepta(string entrada, string esperado) =>
        Assert.Equal(esperado, ReglasConsulta.Texto(entrada));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    public void ElTextoVacioOMuyCortoNoSeAcepta(string? entrada) =>
        Assert.Equal("texto", Assert.Throws<Validacion>(() => ReglasConsulta.Texto(entrada)).Campo);

    [Fact]
    public void ElTextoTieneTope()
    {
        Assert.Equal(1000, ReglasConsulta.Texto(new string('a', 1000)).Length);
        Assert.Throws<Validacion>(() => ReglasConsulta.Texto(new string('a', 1001)));
    }

    [Fact]
    public void LaNotaEsOpcional()
    {
        Assert.Null(ReglasConsulta.Nota(null));
        Assert.Null(ReglasConsulta.Nota("  "));
        Assert.Equal("Resuelta", ReglasConsulta.Nota(" Resuelta "));
        Assert.Throws<Validacion>(() => ReglasConsulta.Nota(new string('a', 501)));
    }

    [Theory]
    [InlineData("/tramites/cedula")]
    [InlineData("/mis-tramites/CAT-2026-000001")]
    [InlineData("/ayuda")]
    public void ElEnlaceVaAUnaPantallaDelPortal(string enlace) =>
        Assert.Equal(enlace, ReglasConsulta.Enlace(enlace));

    [Theory]
    [InlineData("https://otro.example/phishing")]
    [InlineData("//otro.example")]
    [InlineData("//otro")]
    [InlineData("/")]
    [InlineData("/ayuda?x=1")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/../etc")]
    public void ElEnlaceNoSaleDelPortal(string enlace) =>
        Assert.Equal("enlace", Assert.Throws<Validacion>(() => ReglasConsulta.Enlace(enlace)).Campo);
}
