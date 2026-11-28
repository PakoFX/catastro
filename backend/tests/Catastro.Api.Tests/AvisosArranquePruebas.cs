using Microsoft.Extensions.Logging;

namespace Catastro.Api.Tests;

/// <summary>
/// Lo que hace que un pago «no termine» sin dar error se dice en el log al arrancar: llave de firma, contraseña
/// del webhook de Openpay y worker apagado. Nunca se escriben los valores.
/// </summary>
public class AvisosArranquePruebas
{
    private const string Ruta = "/run/secrets/catastro/firma.key";
    private const string Kid = "prod-2026-01";
    private const string Usuario = "openpay-usuario";
    private const string Contrasena = "contrasena-secreta-del-webhook";

    private static Dictionary<string, string?> Completo() => new(StringComparer.Ordinal)
    {
        ["DATABASE_URL"] = "postgres://app@localhost/catastro",
        ["DATABASE_URL_PUBLICO"] = "postgres://publico@localhost/catastro",
        ["FIRMA_LLAVE_PRIVADA_PATH"] = Ruta,
        ["FIRMA_KID"] = Kid,
        ["OPENPAY_WEBHOOK_USER"] = Usuario,
        ["OPENPAY_WEBHOOK_PASSWORD"] = Contrasena,
    };

    private static LogsDePrueba Revisar(Dictionary<string, string?> entorno, bool hayArchivo = true)
    {
        var logs = new LogsDePrueba();
        string? Leer(string n) => entorno.GetValueOrDefault(n);
        AvisosArranque.Revisar(Leer, _ => hayArchivo, Configuracion.DesdeEntorno(Leer), logs);
        Assert.Equal(3, logs.Lineas.Count); // una línea por cosa revisada
        logs.SinSecretos(Contrasena, Usuario, Kid, Ruta);
        return logs;
    }

    private static (LogLevel Nivel, string Texto) Linea(LogsDePrueba logs, string empieza) =>
        Assert.Single(logs.Lineas, l => l.Texto.StartsWith(empieza, StringComparison.Ordinal));

    [Fact]
    public void ConTodoListoSoloHayInformacion()
    {
        var logs = Revisar(Completo());
        Assert.All(logs.Lineas, l => Assert.Equal(LogLevel.Information, l.Nivel));
        Assert.Contains("se emiten recibos", Linea(logs, "firma:").Texto, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("FIRMA_LLAVE_PRIVADA_PATH")]
    [InlineData("FIRMA_KID")]
    public void SinLlaveDeFirmaAvisaQueNoSalenRecibos(string falta)
    {
        foreach (var valor in new string?[] { null, "" })
        {
            var entorno = Completo();
            entorno[falta] = valor;
            var (nivel, texto) = Linea(Revisar(entorno), "firma:");
            Assert.Equal(LogLevel.Warning, nivel);
            Assert.Contains($"faltan {falta}", texto, StringComparison.Ordinal);
            Assert.Contains("No se emitirán recibos oficiales ni cédulas", texto, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ConLaRutaPeroSinElArchivoTambienAvisa()
    {
        var (nivel, texto) = Linea(Revisar(Completo(), hayArchivo: false), "firma:");
        Assert.Equal(LogLevel.Warning, nivel);
        Assert.Contains("archivo que no existe", texto, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("OPENPAY_WEBHOOK_USER")]
    [InlineData("OPENPAY_WEBHOOK_PASSWORD")]
    public void SinUsuarioOContrasenaDelWebhookAvisaDel401(string falta)
    {
        var entorno = Completo();
        entorno.Remove(falta);
        var (nivel, texto) = Linea(Revisar(entorno), "webhook de Openpay:");
        Assert.Equal(LogLevel.Warning, nivel);
        Assert.Contains("401", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void ConWorkerCeroAvisaQueLaColaNoSeProcesa()
    {
        var entorno = Completo();
        entorno["WORKER"] = "0";
        var (nivel, texto) = Linea(Revisar(entorno), "worker");
        Assert.Equal(LogLevel.Warning, nivel);
        Assert.Contains("la cola no se procesa", texto, StringComparison.Ordinal);
        // Cualquier otro valor deja el worker encendido, como decide Program.cs.
        entorno["WORKER"] = "1";
        Assert.Equal(LogLevel.Information, Linea(Revisar(entorno), "worker").Nivel);
    }
}
