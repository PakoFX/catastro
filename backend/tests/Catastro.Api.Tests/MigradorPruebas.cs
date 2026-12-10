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
}
