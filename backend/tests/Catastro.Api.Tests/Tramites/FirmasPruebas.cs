using System.Text;
using Catastro.Api.Infra;
using Catastro.Core.Tramites;

namespace Catastro.Api.Tests.Tramites;

/// <summary>
/// RF-43: la firma de C# es intercambiable con la de Rust. La carga canónica se compara byte a byte con la
/// de serde_json y la firma con un vector de otra implementación de Ed25519 (<c>cryptography</c> de Python).
/// </summary>
public class FirmasPruebas
{
    private static CargaFirmada Carga() =>
        new(Guid.Empty, "recibo_oficial", "REC-2026-0000001", null, string.Concat(Enumerable.Repeat("ab", 32)), null, "dev-2026-01");

    private const string CanonicaDeRust =
        """{"clave":null,"folio":"REC-2026-0000001","kid":"dev-2026-01","sha256":"abababababababababababababababababababababababababababababababab","tipo":"recibo_oficial","uuid":"00000000-0000-0000-0000-000000000000","vigente_hasta":null}""";

    private static readonly byte[] Privada = Enumerable.Repeat((byte)7, 32).ToArray();

    [Fact]
    public void CanonicaOrdenaLlavesYNoLlevaEspacios()
    {
        Assert.Equal(CanonicaDeRust, Encoding.UTF8.GetString(Carga().Canonica()));
        var conFecha = Carga() with { Clave = "0104000101001001000007", VigenteHasta = new DateOnly(2027, 2, 10), Uuid = Guid.Parse("01A1D405-582F-7A5C-AA4B-0CC1DEC0070D") };
        Assert.Equal(
            """{"clave":"0104000101001001000007","folio":"REC-2026-0000001","kid":"dev-2026-01","sha256":"abababababababababababababababababababababababababababababababab","tipo":"recibo_oficial","uuid":"01a1d405-582f-7a5c-aa4b-0cc1dec0070d","vigente_hasta":"2027-02-10"}""",
            conFecha.Json());
    }

    [Fact]
    public void EscapaComoSerde()
    {
        var c = Carga() with { Folio = "a\"b\\c\nñ\u0001" };
        Assert.Contains("\"folio\":\"a\\\"b\\\\c\\nñ\\u0001\"", c.Json(), StringComparison.Ordinal);
    }

    [Fact]
    public void FirmaIgualQueOtraImplementacionDeEd25519()
    {
        Assert.Equal("ea4a6c63e29c520abef5507b132ec5f9954776aebebe7b92421eea691446d22c", Convert.ToHexStringLower(Ed25519.ClavePublica(Privada)));
        Assert.Equal(
            "869d22ad8a1ece4b0b5c996838e57b64c2d14232d1a8053a080720ac2b61f2113d5b2354819e4ee7226d2093e01f245cc070dea416a2b8f6528f8f6c2f5fe207",
            Convert.ToHexStringLower(Ed25519.Firmar(Privada, Carga().Canonica())));
    }

    [Fact]
    public void FirmaYVerificaYRechazaAlteraciones()
    {
        var publica = Ed25519.ClavePublica(Privada);
        var c = Carga();
        var firma = Ed25519.Firmar(Privada, c.Canonica());
        Assert.True(Ed25519.Verificar(publica, c.Canonica(), firma));
        Assert.False(Ed25519.Verificar(publica, (c with { Folio = "REC-2026-0000002" }).Canonica(), firma), "otro folio");
        var f2 = (byte[])firma.Clone();
        f2[0] ^= 1;
        Assert.False(Ed25519.Verificar(publica, c.Canonica(), f2), "firma alterada");
        Assert.False(Ed25519.Verificar(Ed25519.ClavePublica(Enumerable.Repeat((byte)8, 32).ToArray()), c.Canonica(), firma), "otra llave");
        Assert.False(Ed25519.Verificar(publica, c.Canonica(), "corta"u8.ToArray()));
    }

    [Fact]
    public void LaCargaGuardadaEnJsonbSeLeeIgual()
    {
        // jsonb reordena las llaves: al leerla y recanonizarla salen los mismos bytes.
        var desordenada = """{"kid": "dev-2026-01", "tipo": "recibo_oficial", "uuid": "00000000-0000-0000-0000-000000000000", "clave": null, "folio": "REC-2026-0000001", "sha256": "abababababababababababababababababababababababababababababababab", "vigente_hasta": null}""";
        Assert.Equal(CanonicaDeRust, Encoding.UTF8.GetString(CargaFirmada.DesdeJson(desordenada).Canonica()));
    }
}
