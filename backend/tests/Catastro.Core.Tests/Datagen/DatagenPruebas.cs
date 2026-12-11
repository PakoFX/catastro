using Catastro.Core.Valores;
using Catastro.Datagen;

namespace Catastro.Core.Tests.Datagen;

/// <summary>Portadas de crates/datagen (azar, personas y plan): todo sin base de datos.</summary>
public sealed class DatagenPruebas
{
    private static List<Terreno> Terrenos(int n) =>
    [
        .. Enumerable.Range(0, n).Select(i => new Terreno(
            Planes.Zona,
            "01",
            FormattableString.Invariant($"{(i / 20) + 1:D3}"),
            FormattableString.Invariant($"{(i % 20) + 1:D3}"),
            200m,
            i % 7 == 0 ? "COMERCIAL" : "HABITACIONAL",
            Planes.DineroDe(1500.0))),
    ];

    [Fact]
    public void MismaSemillaMismaSecuencia()
    {
        var (a, b) = (new Azar(7), new Azar(7));
        Assert.All(Enumerable.Range(0, 100), _ => Assert.Equal(a.U64(), b.U64()));
        var x = new Azar(1).Entre(2.0, 3.0);
        Assert.InRange(x, 2.0, 3.0);
    }

    /// <summary>SplitMix64 de referencia: con semilla 0, el primer valor es 0xE220A8397B1DCDAF.</summary>
    [Fact]
    public void SplitMix64DeReferencia() => Assert.Equal(0xE220A8397B1DCDAFUL, new Azar(0).U64());

    [Fact]
    public void CurpYRfcValidosYUnicos()
    {
        var ocupadas = new HashSet<string>(StringComparer.Ordinal);
        var ps = Personas.Fisicas(new Azar(1), 2000, ocupadas);
        Assert.Equal(2000, ocupadas.Count);
        foreach (var p in ps)
        {
            Assert.Equal(p.Curp.Valor, Curp.Nueva(p.Curp.Valor).Valor);
            Assert.False(p.Rfc?.EsPersonaMoral ?? false);
        }
        var ms = Personas.Morales(new Azar(1), 50, ps.Count);
        Assert.All(ms, m => Assert.True(m.Rfc.EsPersonaMoral && m.Representante < ps.Count));
        Assert.Equal("PEXANUXEZ", Personas.Plegar("Peña Núñez"));
    }

    [Fact]
    public void DeterministaYClavesValidas()
    {
        var (a, b) = (Planes.Planear(42, Terrenos(300)), Planes.Planear(42, Terrenos(300)));
        Assert.Equal(300, a.Lotes.Count);
        Assert.All(a.Lotes.Zip(b.Lotes), x => Assert.Equal((x.First.Clave, x.First.FechaAlta), (x.Second.Clave, x.Second.FechaAlta)));
        Assert.All(a.Fisicas.Zip(b.Fisicas), x => Assert.Equal(x.First.Curp, x.Second.Curp));
        Assert.Equal(300, a.Lotes.Select(l => l.Clave.Valor).Distinct().Count());
        Assert.All(a.Lotes, l => ClaveCatastral.Nueva(l.Clave.Valor));
    }

    [Fact]
    public void ReservadosYAdeudo()
    {
        var p = Planes.Planear(2026, Terrenos(500));
        Assert.All(p.Lotes.Take(Planes.ReservadosDemo), l => Assert.Empty(l.Propietarios));
        Assert.All(p.Lotes.Skip(Planes.ReservadosDemo), l => Assert.Equal(100m, l.Propietarios.Sum(x => x.Porcentaje)));
        Assert.Equal(Planes.Clave("01", "001", "001"), p.Lotes[0].Clave);
        static int Saldo(Lote l) => l.Historial.Count(b => b.Pagado.ComoDecimal == 0m);
        Assert.Equal((0, 0, 1), (Saldo(p.Lotes[0]), Saldo(p.Lotes[1]), Saldo(p.Lotes[2])));
        Assert.Equal(12, p.Lotes[0].Historial.Count);
        // #646: el bimestre en curso no lleva recargo; el anterior adeudado, sí.
        var deudores = p.Lotes.Where(l => l.Historial.Count(b => b.Pagado.ComoDecimal == 0m) >= 2).ToList();
        Assert.NotEmpty(deudores);
        Assert.All(p.Lotes, l => Assert.Equal(0m, l.Historial[^1].Recargos.ComoDecimal));
        Assert.All(deudores, l => Assert.True(l.Historial[^2].Recargos.ComoDecimal > 0m));
    }
}
