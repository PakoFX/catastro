using Catastro.Api;
using Catastro.Api.Auditoria;
using Catastro.Core;
using Catastro.Core.Valores;

namespace Catastro.Api.Tests;

// Pruebas unitarias de la base de la API (sin BD), portadas de los #[cfg(test)] de crates/api.
public class BasePruebas
{
    [Fact]
    public void BasicAuthDelWebhook()
    {
        // "openpay:secreto" en base64.
        var c = CredencialesWebhook.Nuevas("openpay", "secreto")!;
        Assert.True(c.Aceptan("Basic b3BlbnBheTpzZWNyZXRv"));
        Assert.False(c.Aceptan("Basic b3BlbnBheTpvdHJh"), "contraseña distinta");
        Assert.False(c.Aceptan("Bearer b3BlbnBheTpzZWNyZXRv"));
        Assert.False(c.Aceptan("Basic %%%"));
        Assert.Null(CredencialesWebhook.Nuevas("openpay", ""));
    }

    [Fact]
    public void ClavesDeIdempotencia()
    {
        Assert.True(ClaveIdempotencia.Valida("0195f1c2-7d3e-7a00-8b1c-1234567890ab"));
        Assert.False(ClaveIdempotencia.Valida("corta"));
        Assert.False(ClaveIdempotencia.Valida("con espacio 123"));
        Assert.False(ClaveIdempotencia.Valida(new string('a', 129)));
    }

    [Fact]
    public void HuellaDistingueCuerpoYAlcance()
    {
        var a = Idempotencia.Huella("POST /x", new { m = 1 });
        Assert.Equal(a, Idempotencia.Huella("POST /x", new { m = 1 }));
        Assert.NotEqual(a, Idempotencia.Huella("POST /x", new { m = 2 }));
        Assert.NotEqual(a, Idempotencia.Huella("POST /y", new { m = 1 }));
    }

    [Fact]
    public void HuellaIgualQueRust()
    {
        // sha256("POST /x" ‖ 0x00 ‖ {"m":1}): mismo valor que calcula idempotencia.rs.
        Assert.Equal(
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("POST /x\0{\"m\":1}"u8)),
            Idempotencia.Huella("POST /x", new { m = 1 }));
    }

    [Theory]
    [InlineData(typeof(NoEncontrado), 404, "no-encontrado")]
    [InlineData(typeof(NoAutenticado), 401, "no-autenticado")]
    [InlineData(typeof(NoDisponible), 503, "no-disponible")]
    [InlineData(typeof(InvalidOperationException), 500, "interno")]
    public void ErroresComoProblemas(Type tipo, int status, string clave)
    {
        Exception e = tipo == typeof(NoEncontrado) ? new NoEncontrado("predio")
            : tipo == typeof(NoDisponible) ? new NoDisponible()
            : (Exception)Activator.CreateInstance(tipo)!;
        var p = Problemas.De(e);
        Assert.Equal((status, clave), (p.Status, p.Tipo));
    }

    [Fact]
    public void ValidacionLlevaSuCampo()
    {
        var p = Problemas.De(Validacion.En("curp", new ErrorValor("La CURP no es válida")));
        Assert.Equal(422, p.Status);
        Assert.Equal("validacion-fallida", p.Tipo);
        Assert.Equal("La CURP no es válida", p.Campos!["curp"]);
        Assert.Equal(409, Problemas.De(new TransicionInvalida("trámite", "emitido", "aprobar")).Status);
        Assert.Equal(403, Problemas.De(new SeparacionFunciones("quien captura no autoriza")).Status);
        Assert.Equal(429, Problemas.De(new DemasiadosIntentos("espera 15 minutos")).Status);
    }

    [Fact]
    public void ProblemaEnJsonIgualQueRust()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Problemas.De(new NoAutenticado()), Catastro.Api.Infra.Json.Opciones);
        Assert.Equal("""{"type":"no-autenticado","title":"Inicia sesión para continuar","status":401}""", json);
    }

    [Fact]
    public void ElAuditorNotificaATodosSusObservadores()
    {
        var (a, b) = (new Contador(), new Contador());
        new Auditor([a, b]).Notificar(new EventoSolicitud(
            Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, "GET", "/api/v1/predios/{uuid}", 200, 3, null, null,
            DateTimeOffset.UtcNow));
        Assert.Equal((1, 1), (a.Veces, b.Veces));
    }

    [Fact]
    public void UrlDePostgresACadenaNpgsql()
    {
        var c = Entorno.CadenaNpgsql("postgres://catastro_app:cl%40ve@localhost:5433/catastro");
        Assert.Contains("Host=localhost", c, StringComparison.Ordinal);
        Assert.Contains("Port=5433", c, StringComparison.Ordinal);
        Assert.Contains("Username=catastro_app", c, StringComparison.Ordinal);
        Assert.Contains("Password=cl@ve", c, StringComparison.Ordinal);
        Assert.Contains("Database=catastro", c, StringComparison.Ordinal);
    }

    private sealed class Contador : IObservador
    {
        public int Veces { get; private set; }

        public void Notificar(EventoSolicitud evento) => Veces++;
    }
}
