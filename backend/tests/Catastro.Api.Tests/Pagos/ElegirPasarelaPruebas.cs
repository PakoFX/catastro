using Catastro.Api.Infra;
using Catastro.Core.Pagos;
using Catastro.Core.Valores;
using Microsoft.Extensions.Logging;

namespace Catastro.Api.Tests.Pagos;

/// <summary>Qué pasarela usa la API según <c>OPENPAY_*</c>, y que el log lo diga sin escribir ninguna llave.</summary>
public class ElegirPasarelaPruebas
{
    private const string Merchant = "mzdtln0bmtms6o3kck8f";
    private const string Privada = "sk_secreta_de_prueba_123";

    private static Dictionary<string, string?> Llaves(string baseUrl = "https://sandbox-api.openpay.mx", string merchant = Merchant) => new(StringComparer.Ordinal)
    {
        ["OPENPAY_BASE_URL"] = baseUrl,
        ["OPENPAY_MERCHANT_ID"] = merchant,
        ["OPENPAY_PRIVATE_KEY"] = Privada,
    };

    private static (IPasarelaPago Pasarela, LogsDePrueba Logs) Elegir(Dictionary<string, string?> entorno, string ambiente = "Production")
    {
        var logs = new LogsDePrueba();
        return (ElegirPasarela.Desde(n => entorno.GetValueOrDefault(n), logs, ambiente), logs);
    }

    [Theory]
    [InlineData("Development", "1", true)]
    [InlineData("Test", "1", true)]
    [InlineData("Development", null, false)]
    [InlineData("Test", "0", false)]
    [InlineData("Staging", "1", false)]
    [InlineData("Production", "1", false)]
    public async Task SinLlavesCompletaSoloReferenciasDemo(string ambiente, string? opcion, bool completa)
    {
        var (pasarela, _) = Elegir(new(StringComparer.Ordinal) { ["PASARELA_COMPLETAR"] = opcion }, ambiente);
        var monto = Dinero.Parse("350");
        var cliente = new ClienteCargo("Ana Prueba", Correo.Nuevo("ana@example.com"));
        var spei = await pasarela.CrearCargo(new("SPEI-1", monto, "Cédula", new MetodoCargo.Spei(), cliente));
        var tienda = await pasarela.CrearCargo(new("TIENDA-1", monto, "Cédula", new MetodoCargo.Tienda(DateTimeOffset.UtcNow), cliente));
        var tarjeta = await pasarela.CrearCargo(new("CARD-1", monto, "Cédula",
            new MetodoCargo.Tarjeta("token-ficticio", "sesion-ficticia", "http://localhost"), cliente));

        Assert.Equal(completa ? EstadoCargo.Completed : EstadoCargo.InProgress, spei.Estado);
        Assert.Equal(spei.Estado, tienda.Estado);
        Assert.Equal(!completa, spei.Referencia is not null);
        Assert.Equal(!completa, tienda.Referencia is not null);
        Assert.Equal(EstadoCargo.ChargePending, tarjeta.Estado);
    }

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Development", "1")]
    [InlineData("Test", "1")]
    public void ConLasTresLlavesUsaOpenpayYLoDice(string ambiente, string? opcion)
    {
        var entorno = Llaves();
        entorno["PASARELA_COMPLETAR"] = opcion;
        var (p, logs) = Elegir(entorno, ambiente);
        Assert.IsType<Openpay>(p);
        var (nivel, texto) = Assert.Single(logs.Lineas);
        Assert.Equal(LogLevel.Information, nivel);
        Assert.Contains("Openpay real", texto, StringComparison.Ordinal);
        logs.SinSecretos(Privada, Merchant);
    }

    [Fact]
    public void PasarelaFalsaForzadaAunqueHayaLlaves()
    {
        var entorno = Llaves();
        entorno["PASARELA"] = "falsa";
        var (p, logs) = Elegir(entorno);
        Assert.IsType<PasarelaFalsa>(p);
        var (nivel, texto) = Assert.Single(logs.Lineas);
        Assert.Equal(LogLevel.Warning, nivel); // como en el #65: que se note en el log
        Assert.Contains("PASARELA=falsa", texto, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("OPENPAY_PRIVATE_KEY")]
    [InlineData("OPENPAY_MERCHANT_ID")]
    [InlineData("OPENPAY_BASE_URL")]
    public void SiFaltaUnaVariableCaeALaFalsaConAviso(string falta)
    {
        foreach (var valor in new string?[] { null, "" })
        {
            var entorno = Llaves();
            entorno[falta] = valor;
            var (p, logs) = Elegir(entorno);
            Assert.IsType<PasarelaFalsa>(p);
            var (nivel, texto) = Assert.Single(logs.Lineas);
            Assert.Equal(LogLevel.Warning, nivel);
            Assert.Contains($"faltan {falta}", texto, StringComparison.Ordinal);
            logs.SinSecretos(Privada, Merchant);
        }
    }

    [Fact]
    public void SinNingunaLlaveNombraLasTres()
    {
        var (p, logs) = Elegir([]);
        Assert.IsType<PasarelaFalsa>(p);
        Assert.Contains("OPENPAY_BASE_URL, OPENPAY_MERCHANT_ID, OPENPAY_PRIVATE_KEY", Assert.Single(logs.Lineas).Texto, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://api.openpay.mx", Merchant, "sandbox")] // producción: jamás
    [InlineData("http://sandbox-api.openpay.mx", Merchant, "sandbox")]
    [InlineData("   ", Merchant, "OPENPAY_BASE_URL")]
    [InlineData("https://sandbox-api.openpay.mx", "m/../x", "OPENPAY_MERCHANT_ID")]
    public async Task ConFormatoInvalidoNoTumbaLaApiYLoDiceClaro(string baseUrl, string merchant, string motivo)
    {
        var (p, logs) = Elegir(Llaves(baseUrl, merchant));
        var nc = Assert.IsType<PasarelaNoConfigurada>(p); // antes: excepción al construir el servicio → 500 en todas las rutas de pago
        var (nivel, texto) = Assert.Single(logs.Lineas);
        Assert.Equal(LogLevel.Error, nivel);
        Assert.Contains(motivo, texto, StringComparison.Ordinal);
        Assert.Contains(motivo, nc.Motivo, StringComparison.Ordinal);
        logs.SinSecretos(Privada);

        // Cobrar o re-consultar responde 503 (NoDisponible) con el motivo para el log.
        var solicitud = new SolicitudCargo("OP-1", Dinero.Parse("350"), "Cédula catastral", new MetodoCargo.Spei(), new ClienteCargo("Ana Prueba", Correo.Nuevo("ana@example.com")));
        var e = await Assert.ThrowsAsync<NoDisponible>(() => p.CrearCargo(solicitud));
        Assert.Equal(503, Problemas.De(e).Status);
        Assert.Contains(motivo, e.InnerException!.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<NoDisponible>(() => p.ConsultarCargo("trexeehgngdwetuwusdt"));
    }
}
