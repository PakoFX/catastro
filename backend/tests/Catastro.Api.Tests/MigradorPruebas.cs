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
}
