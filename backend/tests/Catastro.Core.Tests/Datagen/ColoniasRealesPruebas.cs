using Catastro.Datagen;

namespace Catastro.Core.Tests.Datagen;

/// <summary>Las colonias reales (<c>db/colonias/colonias.geojson</c>): lo que el generador lee y valida, sin base de datos.</summary>
public sealed class ColoniasRealesPruebas
{
    private const string Cuadro = """{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,0]]]}""";

    private static string Coleccion(params string[] propiedades) =>
        "{\"type\":\"FeatureCollection\",\"features\":["
        + string.Join(',', propiedades.Select(p => $"{{\"type\":\"Feature\",\"properties\":{p},\"geometry\":{Cuadro}}}"))
        + "]}";

    [Fact]
    public void LeeNombreTipoCpYFuenteEnElOrdenDelArchivo()
    {
        var c = ColoniasReales.Leer(Coleccion(
            """{"nombre":"Centro","tipo":"Colonia","cp":"96400","fuente":"INE"}""",
            """{"nombre":" Mundo Nuevo ","tipo":"Congregación","cp":"96386","fuente":"INEGI (DENUE)"}"""));
        Assert.Equal([new("Centro", "Colonia", "96400", "INE"), new ColoniaReal("Mundo Nuevo", "Congregación", "96386", "INEGI (DENUE)")], c);
    }

    [Theory]
    [InlineData("""{"tipo":"Colonia","cp":"96400","fuente":"INE"}""", "nombre")]
    [InlineData("""{"nombre":"  ","tipo":"Colonia","cp":"96400","fuente":"INE"}""", "nombre")]
    [InlineData("""{"nombre":"Centro","cp":"96400","fuente":"INE"}""", "tipo")]
    [InlineData("""{"nombre":"Centro","tipo":"Colonia","cp":96400,"fuente":"INE"}""", "cp")]
    [InlineData("""{"nombre":"Centro","tipo":"Colonia","cp":"9640","fuente":"INE"}""", "CP inválido")]
    [InlineData("""{"nombre":"Centro","tipo":"Colonia","cp":"96400"}""", "fuente")]
    public void RechazaUnaColoniaIncompleta(string propiedades, string falta)
    {
        var e = Assert.Throws<InvalidDataException>(() => ColoniasReales.Leer(Coleccion(propiedades)));
        Assert.Contains(falta, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RechazaUnaColoniaSinPoligono()
    {
        const string sinGeometria = """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"nombre":"Centro","tipo":"Colonia","cp":"96400","fuente":"INE"},"geometry":null}]}""";
        Assert.Throws<InvalidDataException>(() => ColoniasReales.Leer(sinGeometria));
    }

    /// <summary>El archivo del repo: todas válidas, sin nombre y CP repetidos, y la mayoría del INE.</summary>
    [Fact]
    public void ElArchivoDelRepoEsValido()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "db", "colonias", "colonias.geojson")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        var c = ColoniasReales.Leer(File.ReadAllText(Path.Combine(dir.FullName, "db", "colonias", "colonias.geojson")));
        Assert.InRange(c.Count, 150, 300);
        Assert.True(c.Count(x => x.Fuente == "INE") > c.Count * 9 / 10);
        Assert.Equal(c.Count, c.Select(x => (x.Nombre, x.Cp)).Distinct().Count());
    }
}
