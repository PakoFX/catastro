using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

public class InePruebas
{
    [Fact]
    public void Dio_8_LosNumerosDeLaIneSonDeNueveDigitos()
    {
        var n = NumerosIne.Nuevos(" 900000001 ", "000000001");
        Assert.Equal(("900000001", "000000001"), (n.Cic, n.Ciudadano));
    }

    [Theory]
    [InlineData("90000000", "000000001", "cic")]
    [InlineData("90000000A", "000000001", "cic")]
    [InlineData(null, "000000001", "cic")]
    [InlineData("900000001", "0000000011", "identificador_ciudadano")]
    [InlineData("900000001", "٠٠٠٠٠٠٠٠١", "identificador_ciudadano")]
    public void Dio_8_UnNumeroMalEscritoDiceSuCampo(string? cic, string? ciudadano, string campo) =>
        Assert.Equal(campo, Assert.Throws<Validacion>(() => NumerosIne.Nuevos(cic, ciudadano)).Campo);

    private static readonly string Curp = Catastro.Core.Valores.Curp.Completar("XAXB000101HVZXXX0").Valor;

    [Fact]
    public void Dio_8_LaCurpYElNombreSeComparanPorSeparado()
    {
        var otra = Catastro.Core.Valores.Curp.Completar("XAXC000101HVZXXX0").Valor;
        var frente = FrenteIne.Nuevo(Curp.ToLowerInvariant(), "PEREZ LOPEZ ANA");
        Assert.Equal(new CotejoIne(true, true), frente.Cotejar(new(Curp, "Ana Pérez López")));
        Assert.Equal(new CotejoIne(false, true), frente.Cotejar(new(otra, "Ana Pérez López")));
        Assert.Equal(new CotejoIne(true, false), frente.Cotejar(new(Curp, "Luis Pérez López")));
        Assert.Equal(new CotejoIne(false, false), frente.Cotejar(new(null, "")));
    }

    [Fact]
    public void Dio_8_UnaCurpMalEscritaOUnNombreVacioDicenSuCampo()
    {
        Assert.Equal("curp", Assert.Throws<Validacion>(() => FrenteIne.Nuevo("XAXB000101HVZXXX", "Ana")).Campo);
        Assert.Equal("curp", Assert.Throws<Validacion>(() => FrenteIne.Nuevo(null, "Ana")).Campo);
        Assert.Equal("nombre", Assert.Throws<Validacion>(() => FrenteIne.Nuevo(Curp, " . ")).Campo);
    }
}
