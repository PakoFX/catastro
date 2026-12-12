using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Catastro.Api.Dominio.Cuentas;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Microsoft.Extensions.Logging.Abstractions;

namespace Catastro.Api.Tests.Cuentas;

/// <summary>
/// Compatibilidad byte a byte con la API de Rust: los hashes, secretos TOTP y correos que ya están en
/// la base deben seguir funcionando. Los vectores salen de implementaciones independientes.
/// </summary>
public class InfraCuentasPruebas
{
    private const string Llave = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";

    [Fact]
    public async Task ArgonHasheaYVerifica()
    {
        var c = Contrasena.Nueva("catastro-coatza-2026");
        var h = await new Argon().Hashear(c);
        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", h, StringComparison.Ordinal);
        Assert.True(await new Argon().Verificar(c, h));
        Assert.False(await new Argon().Verificar(Contrasena.Nueva("otra-contrasena-larga"), h));
        Assert.False(await new Argon().Verificar(c, "$argon2id$falso"));
    }

    /// <summary>Hash hecho por libargon2 (argon2-cffi) con los parámetros de Rust: C# lo verifica igual.</summary>
    [Fact]
    public async Task ArgonVerificaHashesDeLaImplementacionDeReferencia()
    {
        const string deReferencia = "$argon2id$v=19$m=19456,t=2,p=1$ZM2iYOFES66sdD/pRlWpxQ$Ywr/Lk9C3arfNSw/rqq+zN476ITwJ8LT7WOLUhhjqPA";
        Assert.True(await new Argon().Verificar(Contrasena.Nueva("catastro-coatza-2026"), deReferencia));
        Assert.False(await new Argon().Verificar(Contrasena.Nueva("catastro-coatza-2027"), deReferencia));
    }

    [Fact]
    public void VectorDelRfc6238()
    {
        // RFC 6238, apéndice B: secreto ASCII "12345678901234567890", T = 59 → 94287082 (8 dígitos).
        var b32 = Base32.Codificar("12345678901234567890"u8);
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", b32);
        Assert.True(Totp.Verificar(b32, "287082", 59));
        Assert.False(Totp.Verificar(b32, "287083", 59));
        Assert.False(Totp.Verificar(b32, "287082", 59 + 120), "fuera de la ventana");
        Assert.True(Totp.Verificar(b32, "287082", 59 + 30), "±1 paso");
        Assert.Throws<FormatException>(() => Totp.Verificar("no-es-base32!", "287082", 59));
    }

    /// <summary>El paso que se guarda para no aceptar el mismo código dos veces es el del código, no el del reloj.</summary>
    [Fact]
    public void PasoDelCodigo()
    {
        var b32 = Base32.Codificar("12345678901234567890"u8);
        Assert.Equal(1L, Totp.Paso(b32, "287082", 59));
        Assert.Equal(1L, Totp.Paso(b32, "287082", 59 + 30));
        Assert.Equal(1L, Totp.Paso(b32, "287082", 30 - 1));
        Assert.Null(Totp.Paso(b32, "287082", 59 + 60));
        Assert.Null(Totp.Paso(b32, "28708", 59));
    }

    /// <summary>nonce ‖ cifrado ‖ tag generado con <c>cryptography</c> (Python): mismo formato que el crate aes-gcm.</summary>
    [Fact]
    public void DescifraLoQueCifroOtraImplementacion()
    {
        var guardado = Convert.FromHexString(
            "000102030405060708090a0b0d40854c9cd6864bc809c7c082b9203d97269c18c94022330c5805d736ac4de8");
        Assert.Equal("JBSWY3DPEHPK3PXP", Totp.DesdeHex(Llave).Descifrar(guardado));
    }

    [Fact]
    public void CifraIdaYVueltaYRechazaAlteraciones()
    {
        var t = Totp.DesdeHex(Llave);
        var (b32, uri) = Totp.NuevoSecreto("ana@correo.mx");
        Assert.Equal(32, b32.Length);
        Assert.Contains(b32, uri, StringComparison.Ordinal);
        var c = t.Cifrar(b32);
        Assert.Equal(b32, t.Descifrar(c));
        c[20] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => t.Descifrar(c));
        Assert.Throws<InvalidOperationException>(() => Totp.DesdeHex("corta"));
    }

    [Fact]
    public void CorreoEscapaYTraeTodo()
    {
        var m = Correos.Verificacion(Correo.Nuevo("ana@correo.mx"), "https://x.mx/v?token=a&b=<c>");
        Assert.Contains("cid:logo", m.Html, StringComparison.Ordinal);
        Assert.Contains("https://x.mx/v?token=a&amp;b=&lt;c&gt;", m.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<c>", m.Html, StringComparison.Ordinal);
        Assert.Contains(Plantilla.Leyenda, m.Html, StringComparison.Ordinal);
        Assert.Contains(Plantilla.Leyenda, m.Texto, StringComparison.Ordinal);
        Assert.Contains("https://x.mx/v?token=a&b=<c>", m.Texto, StringComparison.Ordinal);
        Assert.True(Plantilla.LogoPng.Length > 1000 && Plantilla.LogoPng[1] == (byte)'P', "el logo PNG va incrustado");
    }

    [Fact]
    public async Task ResendMandaLoQueEsperaYPropagaErrores()
    {
        var m = new EnviarCorreo(Correo.Nuevo("ana@correo.mx"), "Verifica tu correo", "<p>hola</p>", "hola");
        var servidor = new ResendDePrueba();
        using var http = new HttpClient(servidor) { BaseAddress = new Uri("https://resend.prueba/") };
        await new Resend(http, "re_prueba", "Catastro <no@x.mx>", NullLogger<Resend>.Instance).Enviar(m);
        await Assert.ThrowsAsync<HttpRequestException>(
            () => new Resend(http, "re_otra", "Catastro <no@x.mx>", NullLogger<Resend>.Instance).Enviar(m));
    }

    [Fact]
    public void LaLlaveDeIdempotenciaEsLaMismaSoloParaElMismoCorreo()
    {
        var m = new EnviarCorreo(Correo.Nuevo("ana@correo.mx"), "Verifica tu correo", "<p>hola</p>", "hola");
        Assert.Equal(Resend.LlaveIdempotencia(m), Resend.LlaveIdempotencia(m with { }));
        Assert.NotEqual(Resend.LlaveIdempotencia(m), Resend.LlaveIdempotencia(m with { Asunto = "Otro" }));
        Assert.NotEqual(Resend.LlaveIdempotencia(m), Resend.LlaveIdempotencia(m with { Para = Correo.Nuevo("beto@correo.mx") }));
        Assert.True(Resend.LlaveIdempotencia(m).Length <= 256, "Resend acepta llaves de hasta 256 caracteres");
    }

    [Fact]
    public void Issue693_LaLlaveDelAvisoDistingueCargosDelMismoImporte()
    {
        var para = Correo.Nuevo("ana@correo.mx");
        const string folio = "CAT-2026-000693";
        const string enlace = "https://catastro.prueba/mis-tramites/CAT-2026-000693";
        var monto = Dinero.Nuevo(500);
        var primero = Correos.DevolucionRealizada(para, new PagoId(1), folio, monto, enlace);
        var segundo = Correos.DevolucionRealizada(para, new PagoId(2), folio, monto, enlace);

        Assert.Equal(primero.Html, segundo.Html);
        Assert.NotEqual(Resend.LlaveIdempotencia(primero), Resend.LlaveIdempotencia(segundo));
        Assert.Equal(Resend.LlaveIdempotencia(primero), Resend.LlaveIdempotencia(primero with { }));
    }

    [Fact]
    public void ElRegistroReportaTodosLosCamposInvalidosJuntos()
    {
        var e = Assert.Throws<ValidacionCampos>(() =>
            new SolicitudRegistro("Ana", "Pérez", null, "NOESCURP", null, "ana@", "123", "corta").Validar());
        Assert.Equal(["celular", "contrasena", "correo", "curp"], e.Campos.Keys);
    }

    /// <summary>Hace de api.resend.com: 200 solo si llega exactamente lo que Resend espera.</summary>
    private sealed class ResendDePrueba : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var c = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var r = c.RootElement;
            var ok = request.RequestUri!.AbsolutePath == "/emails"
                && request.Headers.Authorization?.ToString() == "Bearer re_prueba"
                && r.GetProperty("to")[0].GetString() == "ana@correo.mx"
                && r.GetProperty("subject").GetString() == "Verifica tu correo"
                && r.GetProperty("from").GetString() == "Catastro <no@x.mx>"
                && r.GetProperty("text").GetString() == "hola"
                && r.GetProperty("attachments")[0].GetProperty("content_id").GetString() == "logo"
                && request.Headers.TryGetValues("Idempotency-Key", out var llave) && llave.Single().StartsWith("correo-", StringComparison.Ordinal);
            return ok
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
                {
                    Content = new StringContent("""{"message":"rechazado"}""", Encoding.UTF8, "application/json"),
                };
        }
    }
}
