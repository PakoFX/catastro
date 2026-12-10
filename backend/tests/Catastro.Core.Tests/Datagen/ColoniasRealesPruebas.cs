using Catastro.Datagen;

namespace Catastro.Core.Tests.Datagen;

/// <summary>#495: reglas de las colonias reales (OSM + SEPOMEX), sin base de datos.</summary>
public sealed class ColoniasRealesPruebas
{
    [Theory]
    [InlineData("Lic. Luis Echeverría Álvarez", "luis echeverria alvarez")]
    [InlineData("Licenciado Luis Echeverría Álvarez", "luis echeverria alvarez")]
    [InlineData("Coatzacoalcos Centro", "centro")]
    [InlineData("Fraccionamiento  Ciudad Olmeca", "ciudad olmeca")]
    [InlineData("La Cangrejera (Gavilán Sur)", "la cangrejera gavilan sur")]
    [InlineData("Colonia", "colonia")]
    public void NormalizaNombresParaCompararlos(string nombre, string esperado) => Assert.Equal(esperado, ColoniasReales.Normalizar(nombre));

    [Fact]
    public void ElCatalogoQuitaLoQueNoEsColoniaYLosRepetidos()
    {
        const string csv = """
            nombre,tipo_asentamiento,codigo_postal,zona,fuente
            Santa María,Colonia,96536,Urbana,x
            Santa María,Fraccionamiento,96536,Urbana,x
            Complejo Pajaritos,Zona industrial,96380,Urbana,x
            Rincón Grande,Ranchería,96386,Rural,x
            Ejidal,Colonia,96380,Urbana,x
            Ejidal,Colonia,96495,Urbana,x
            """;
        var c = ColoniasReales.Catalogo(csv.Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.Equal(
            [new("Santa María", "Colonia", "96536"), new("Ejidal", "Colonia", "96380"), new Asentamiento("Ejidal", "Colonia", "96495")],
            c);
    }

    [Fact]
    public void CadaColoniaTomaUnNombreRealSinRepetirYConElCpDeSuZona()
    {
        Asentamiento[] catalogo =
        [
            new("Coatzacoalcos Centro", "Colonia", "96400"),
            new("Ejidal", "Colonia", "96380"),
            new("Ejidal", "Colonia", "96410"),
            new("Allende Centro", "Colonia", "96380"),
            new("Nueva Pajaritos", "Colonia", "96380"),
            new("Ciudad Olmeca", "Fraccionamiento", "96535"),
            new("Barrillas", "Colonia", "96535"),
            new("Tierra Nueva", "Colonia", "96496"),
        ];
        // Ciudad al oeste (x≈0), Allende al este (x≈0.05); Olmeca al sur.
        Lugar[] poligonos =
        [
            new("Centro", 0, 0),
            new("Allende Centro", 0.05, 0),
            new("Ejidal", 0.051, 0.001), // la de Allende: su CP 96380 ya está ubicado ahí
            new("El Bohío", 0.001, 0.001), // sin SEPOMEX: el CP más cercano
        ];
        Lugar[] puntos = [new("Ciudad Olmeca", 0, -0.05), new("El Chapo", 0.2, 0.2)];
        Grupo[] grupos = [new(0, 0.0005, -0.0495), new(1, 0.049, 0.002), new(2, 0.002, 0.002), new(3, 0, -0.051)];

        var (osm, deGrupos) = ColoniasReales.Asignar(catalogo, poligonos, puntos, grupos);

        Assert.Equal(new ColoniaReal("Centro", "Colonia", "96400"), osm[0]);
        Assert.Equal(new ColoniaReal("Allende Centro", "Colonia", "96380"), osm[1]);
        Assert.Equal(new ColoniaReal("Ejidal", "Colonia", "96380"), osm[2]);
        Assert.Equal(new ColoniaReal("El Bohío", "Colonia", "96400"), osm[3]);
        // El punto nombra al grupo más cercano; los demás, el asentamiento libre de CP más cercano.
        Assert.Equal(new ColoniaReal("Ciudad Olmeca", "Fraccionamiento", "96535"), deGrupos[0]);
        Assert.Equal("96380", deGrupos[1].Cp);
        Assert.Equal("Barrillas", deGrupos[3].Nombre); // ubicado por Olmeca (96535), como Tierra Nueva: decide el orden
        Assert.Equal(new ColoniaReal("Ejidal", "Colonia", "96410"), deGrupos[2]); // 96410 se ubica con 96400, el más cercano en número
        // Un nombre se repite solo si SEPOMEX lo trae con otro CP (como «Ejidal»).
        var todas = osm.Concat(deGrupos.Values).Select(c => (c.Nombre, c.Cp)).ToList();
        Assert.Equal(todas.Count, todas.Distinct().Count());
    }

    [Fact]
    public void LaAsignacionEsDeterminista()
    {
        var catalogo = Enumerable.Range(0, 20).Select(i => new Asentamiento($"Colonia {i}", "Colonia", (96400 + i * 10).ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        Lugar[] poligonos = [new("Colonia 0", 0, 0), new("Colonia 5", 0.02, 0.01)];
        var grupos = Enumerable.Range(0, 10).Select(i => new Grupo(i, i * 0.003, i % 3 * 0.004)).ToList();
        var a = ColoniasReales.Asignar(catalogo, poligonos, [], grupos);
        var b = ColoniasReales.Asignar(catalogo, poligonos, [], grupos);
        Assert.Equal(a.Poligonos, b.Poligonos);
        Assert.Equal(a.Grupos.OrderBy(k => k.Key), b.Grupos.OrderBy(k => k.Key));
        Assert.Equal(10, a.Grupos.Values.Select(c => c.Nombre).Distinct(StringComparer.Ordinal).Count());
    }
}
