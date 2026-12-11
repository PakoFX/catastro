using Catastro.Core.Predios;

namespace Catastro.Core.Tests.Predios;

// Portadas de crates/core/src/predios.rs.
public class PrediosPruebas
{
    [Fact]
    public void EstadosYPermisos()
    {
        var dir = new Actor(new UsuarioId(1), new PersonaId(1), Rol.Director);
        var edi = dir with { Rol = Rol.Gestor };
        Assert.Equal(EstadoPredio.Activo, ReglasPredio.Aplicar(EstadoPredio.EnTramite, EventoPredio.Autorizar, dir));
        Assert.Throws<Prohibido>(() => ReglasPredio.Aplicar(EstadoPredio.EnTramite, EventoPredio.Autorizar, edi));
        Assert.Throws<TransicionInvalida>(() => ReglasPredio.Aplicar(EstadoPredio.Baja, EventoPredio.Resolver, dir));
        Assert.Equal(EstadoPredio.EnControversia, ReglasPredio.Aplicar(EstadoPredio.Activo, EventoPredio.Oponerse, null));
    }

    [Fact]
    public void ExentosYTitular()
    {
        Assert.True(TipoRegistro.Ejido.EsExento() && !TipoRegistro.Privado.EsExento());
        static Copropietario C(long id, string nombre, decimal porcion) => new(new PersonaId(id), nombre, porcion);
        Assert.Equal("ANA", ReglasPredio.TitularDe([C(1, "ANA", 100m)]));
        Assert.Equal("LUIS y copropietarios", ReglasPredio.TitularDe([C(1, "ANA", 30m), C(2, "LUIS", 50m), C(3, "EVA", 20m)]));
        Assert.Equal("ANA y copropietario", ReglasPredio.TitularDe([C(1, "ANA", 50m), C(2, "LUIS", 50m)]));
        Assert.Null(ReglasPredio.TitularDe([]));
        Assert.Equal("ANA", ReglasPredio.TitularCon("ANA", 0));
        Assert.Equal("ANA y copropietarios", ReglasPredio.TitularCon("ANA", 2));
    }

    [Fact]
    public void TeselasFiltrosEIntentos()
    {
        _ = Tesela.Nueva(15, 7_000, 14_000);
        Assert.Throws<Validacion>(() => Tesela.Nueva(2, 4, 0));
        Assert.Throws<Validacion>(() => Tesela.Nueva(23, 0, 0));
        var f = FiltroPredios.Nuevo("  ", null, 3, 20);
        Assert.Equal((null, 40L), (f.Texto, f.Desplazamiento));
        Assert.Throws<Validacion>(() => FiltroPredios.Nuevo(null, null, 0, 20));
        Assert.Throws<Validacion>(() => FiltroPredios.Nuevo(null, null, 1, 101));
        Assert.Equal("García", FiltroPredios.Nuevo(" García ", null, 1, 20).Texto);
        Assert.Throws<Validacion>(() => FiltroPredios.Nuevo("a\0b", null, 1, 20));
        Assert.Throws<Validacion>(() => FiltroPredios.Nuevo(new string('a', FiltroPredios.MaxTexto + 1), null, 1, 20));
        ReglasPredio.PuedeIntentarVincular(4);
        Assert.Throws<DemasiadosIntentos>(() => ReglasPredio.PuedeIntentarVincular(5));
    }

    [Theory]
    [InlineData("01 040 0001 65 002 007 00 00 9", "0104000016500200700009")]
    [InlineData("01-040-0001", "010400001")]
    [InlineData("0104", "0104")]
    [InlineData("Magnolia 114", null)]
    [InlineData("calle - 3", null)]
    public void LaClaveSeBuscaSinEspaciosNiGuiones(string texto, string? prefijo) =>
        Assert.Equal(prefijo, FiltroPredios.Nuevo(texto, null, 1, 20).PrefijoClave);

    [Theory]
    [InlineData("Magnolia 114", "Magnolia", "114")]
    [InlineData("Av. Juárez  27B", "Av. Juárez", "27B")]
    [InlineData("Calle 5 de Mayo 300", "Calle 5 de Mayo", "300")]
    [InlineData("Hidalgo #152", "Hidalgo", "152")]
    [InlineData("Hidalgo, 152", "Hidalgo", "152")]
    [InlineData("Hidalgo No. 152", "Hidalgo", "152")]
    [InlineData("Centeno 12", "Centeno", "12")]
    public void CalleYNumero(string texto, string calle, string numero) =>
        Assert.Equal((calle, numero), FiltroPredios.Nuevo(texto, null, 1, 20).CalleYNumero);

    [Theory]
    [InlineData("Col. Centro", "Centro")]
    [InlineData("colonia Petrolera", "Petrolera")]
    [InlineData("Fracc. Las Palmas", "Las Palmas")]
    [InlineData("Colosio", "Colosio")]
    [InlineData("Col.", "Col.")]
    public void LaColoniaSeBuscaSinSuPrefijo(string texto, string buscado) =>
        Assert.Equal(buscado, FiltroPredios.Nuevo(texto, null, 1, 20).TextoBuscado);

    [Theory]
    [InlineData("Magnolia")]
    [InlineData("01 040 0001")]
    [InlineData("Calle 20 de Noviembre")]
    [InlineData("Lote 12AB")]
    public void SinNumeroAlFinalNoEsCalleYNumero(string texto) =>
        Assert.Null(FiltroPredios.Nuevo(texto, null, 1, 20).CalleYNumero);
}
