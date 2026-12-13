using System.Security.Cryptography;
using System.Text;
using Catastro.Api.Infra.Postgres;

namespace Catastro.Api.Tests;

public sealed class MigradorPruebas
{
    private static byte[] Huella(string s) => SHA384.HashData(Encoding.UTF8.GetBytes(s));

    /// <summary>Una base migrada por Rust en Windows guardó la huella con CRLF: es la misma migración.</summary>
    [Fact]
    public void ReconoceLaHuellaConCrlfYRechazaUnCambioReal()
    {
        var m = new Migrador.Migracion(9, "x", "SELECT 1;\nSELECT 2;\n", Huella("SELECT 1;\nSELECT 2;\n"));
        Assert.True(Migrador.Coincide(m, m.Checksum));
        Assert.True(Migrador.Coincide(m, Huella("SELECT 1;\r\nSELECT 2;\r\n")));
        Assert.False(Migrador.Coincide(m, Huella("SELECT 1;\nSELECT 3;\n")));
        Assert.False(Migrador.Coincide(m, Huella("SELECT 1; \r\nSELECT 2;\r\n")));
    }

    /// <summary>
    /// El migrador identifica cada migración por su número: dos archivos con el mismo número rompen
    /// <c>migrar</c> en una base nueva. Pasa cuando dos PR toman el mismo número y se fusionan casi a la vez.
    /// </summary>
    [Fact]
    public void NingunNumeroDeMigracionSeRepite()
    {
        var repetidos = Migrador.Leer(Migrador.Carpeta()).GroupBy(m => m.Version).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key:0000}: {string.Join(", ", g.Select(m => m.Descripcion))}");
        Assert.Empty(repetidos);
    }

    /// <summary>
    /// Desde la 0140 las migraciones nuevas llevan la fecha y hora UTC en que se crearon (<c>AAAAMMDDHHMM_nombre.sql</c>,
    /// <c>make migracion NOMBRE=…</c>): dos PR en paralelo ya no toman el mismo número. Los números de 4 cifras se
    /// quedan como están, pero no se agrega uno nuevo.
    /// </summary>
    [Fact]
    public void LasMigracionesNuevasLlevanFecha()
    {
        const long ultimaConNumero = 140;
        var malas = Migrador.Leer(Migrador.Carpeta())
            .Where(m => m.Version > ultimaConNumero && !FechaValida(m.Version))
            .Select(m => $"{m.Version}: {m.Descripcion} (usa make migracion NOMBRE=…)");
        Assert.Empty(malas);

        static bool FechaValida(long version) =>
            DateTime.TryParseExact(version.ToString(System.Globalization.CultureInfo.InvariantCulture), "yyyyMMddHHmm",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var f)
            && f >= new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Unspecified);
    }
}
