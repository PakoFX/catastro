using Catastro.Core.Predios;
using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Predios;

/// <summary>RF-MOV-12: qué ve cada quien del historial del predio.</summary>
public class HistorialPruebas
{
    private static DuenoHistorial Fisica(string nombres, string paterno, string? materno, bool yo = false, bool propio = false) =>
        new(nombres, paterno, materno, null, 100m, new DateOnly(2020, 1, 1), new DateOnly(2024, 5, 1), "CAT-2020-000001", yo, propio);

    private static MovimientoHistorial Movimiento(EstadoTramite estado, bool propio) =>
        new(TipoTramite.CambioPropietario, estado, "objeto", DateTimeOffset.UnixEpoch, null, "CAT-2026-000009", propio);

    [Theory]
    [InlineData("Juan Carlos", "Pérez", "López", "Juan P. L.")]
    [InlineData("ana", "ruiz", null, "ana R.")]
    [InlineData(" María  ", " de la Cruz", "  ñúñez", "María D. Ñ.")]
    public void Rf_Mov_12_NombreAbreviado(string nombres, string paterno, string? materno, string esperado) =>
        Assert.Equal(esperado, ReglasHistorial.NombreAbreviado(Fisica(nombres, paterno, materno)));

    [Fact]
    public void Rf_Mov_12_LaRazonSocialVaCompleta()
    {
        var moral = new DuenoHistorial(null, null, null, "Constructora del Golfo SA de CV", 50m, new DateOnly(2021, 3, 1), null, null, false, false);
        Assert.Equal("Constructora del Golfo SA de CV", ReglasHistorial.NombreAbreviado(moral));
        Assert.Equal("Constructora del Golfo SA de CV", ReglasHistorial.NombreCompleto(moral));
    }

    [Fact]
    public void Rf_Mov_12_ElCiudadanoVeAbreviadosALosDemasYCompletoASiMismo()
    {
        var duenos = new[] { Fisica("Juan Carlos", "Pérez", "López"), Fisica("Eva", "Soto", null, yo: true, propio: true) };

        var ciudadano = ReglasHistorial.Duenos(duenos, completo: false);
        Assert.Equal(("Juan P. L.", (string?)null), (ciudadano[0].Nombre, ciudadano[0].Folio));
        Assert.Equal(("Eva Soto", (string?)"CAT-2020-000001"), (ciudadano[1].Nombre, ciudadano[1].Folio));

        var personal = ReglasHistorial.Duenos(duenos, completo: true);
        Assert.Equal(("Juan Carlos Pérez López", (string?)"CAT-2020-000001"), (personal[0].Nombre, personal[0].Folio));
    }

    [Fact]
    public void Rf_Mov_12_DeLoAjenoElCiudadanoSoloVeLoEmitidoYSinFolio()
    {
        var movimientos = new[]
        {
            Movimiento(EstadoTramite.Emitido, propio: false),
            Movimiento(EstadoTramite.EnRevision, propio: false),
            Movimiento(EstadoTramite.Rechazado, propio: false),
            Movimiento(EstadoTramite.EnRevision, propio: true),
        };

        var ciudadano = ReglasHistorial.Movimientos(movimientos, completo: false);
        Assert.Equal(
            [(EstadoTramite.Emitido, (string?)null), (EstadoTramite.EnRevision, "CAT-2026-000009")],
            ciudadano.Select(m => (m.Estado, m.Folio)));

        var personal = ReglasHistorial.Movimientos(movimientos, completo: true);
        Assert.Equal(4, personal.Count);
        Assert.All(personal, m => Assert.Equal("CAT-2026-000009", m.Folio));
    }
}
