using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Catastro.Api.Infra;
using Catastro.Core.Pagos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Catastro.Api.Tests.Pagos;

/// <summary>
/// Portadas de los #[cfg(test)] de infra/openpay.rs, con las mismas respuestas grabadas del sandbox
/// (<c>tests/fixtures/openpay/</c>).
/// </summary>
public class OpenpayPruebas
{
    internal static string Fixture(string nombre)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, "tests", "fixtures", "openpay", nombre);
            if (File.Exists(ruta))
            {
                return File.ReadAllText(ruta);
            }
        }
        throw new FileNotFoundException(nombre);
    }

    private static Dinero P(string s) => Dinero.Parse(s);

    private static SolicitudCargo Solicitud(MetodoCargo metodo, string monto = "350") =>
        new("OP-0001", P(monto), "Cédula catastral", metodo, new ClienteCargo("Ana Prueba", Correo.Nuevo("ana@example.com")));

    private static MetodoCargo.Tarjeta Tarjeta() =>
        new("kioyrvlyhdujdjatjwmt", "kR1MiQhz2otdIuUlQkbEyitIqVMiI16f", "http://localhost:5173/pagos/retorno");

    [Fact]
    public void Rf_Pag_02_CuerpoDeTarjetaCon3dsYSinDatosDeTarjeta()
    {
        var texto = Openpay.CuerpoCargo(Solicitud(Tarjeta()));
        Assert.Contains("\"amount\":350.00", texto, StringComparison.Ordinal); // importe exacto, no flotante
        var c = JsonElement.Parse(texto);
        Assert.Equal("card", c.GetProperty("method").GetString());
        Assert.Equal("kioyrvlyhdujdjatjwmt", c.GetProperty("source_id").GetString());
        Assert.Equal("kR1MiQhz2otdIuUlQkbEyitIqVMiI16f", c.GetProperty("device_session_id").GetString());
        Assert.True(c.GetProperty("use_3d_secure").GetBoolean());
        Assert.Equal("http://localhost:5173/pagos/retorno", c.GetProperty("redirect_url").GetString());
        Assert.Equal("OP-0001", c.GetProperty("order_id").GetString());
        Assert.Equal("MXN", c.GetProperty("currency").GetString());
        Assert.Equal("Ana Prueba", c.GetProperty("customer").GetProperty("name").GetString());
        Assert.Equal("ana@example.com", c.GetProperty("customer").GetProperty("email").GetString());
        Assert.False(c.TryGetProperty("due_date", out _));
        Assert.False(c.TryGetProperty("card", out _));
        Assert.DoesNotContain("card_number", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Rf_Pag_03_CuerpoSpeiYTienda()
    {
        var limite = new DateTimeOffset(2026, 11, 21, 5, 59, 59, TimeSpan.Zero);
        var spei = JsonElement.Parse(Openpay.CuerpoCargo(Solicitud(new MetodoCargo.Spei(limite))));
        Assert.Equal("bank_account", spei.GetProperty("method").GetString());
        Assert.Equal("2026-11-20T23:59:59", spei.GetProperty("due_date").GetString());
        foreach (var campo in new[] { "source_id", "device_session_id", "use_3d_secure", "redirect_url" })
        {
            Assert.False(spei.TryGetProperty(campo, out _), $"{campo} no va en SPEI");
        }
        // 21 nov 05:59:59 UTC = 20 nov 23:59:59 en Coatzacoalcos.
        var texto = Openpay.CuerpoCargo(Solicitud(new MetodoCargo.Tienda(limite), "120.5"));
        Assert.Contains("\"amount\":120.50", texto, StringComparison.Ordinal);
        var tienda = JsonElement.Parse(texto);
        Assert.Equal("store", tienda.GetProperty("method").GetString());
        Assert.Equal("2026-11-20T23:59:59", tienda.GetProperty("due_date").GetString());
    }

    [Fact]
    public void InterpretaCargosGrabadosDelSandbox()
    {
        var spei = Openpay.Interpretar(200, Fixture("cargo_spei.json"));
        Assert.Equal(("trexeehgngdwetuwusdt", EstadoCargo.InProgress, P("350"), "000000000000000001"), (spei.OpenpayId, spei.Estado, spei.Monto, spei.Referencia));
        Assert.Equal(((string?)null, (string?)null, (string?)null), (spei.Url3ds, spei.Autorizacion, spei.UrlComprobante));

        var tienda = Openpay.Interpretar(200, Fixture("cargo_tienda.json"));
        Assert.Equal((EstadoCargo.InProgress, P("120.50"), "1010103118486783"), (tienda.Estado, tienda.Monto, tienda.Referencia));
        Assert.Contains("/barcode/1010103118486783", tienda.UrlComprobante, StringComparison.Ordinal);

        var tds = Openpay.Interpretar(200, Fixture("cargo_tarjeta_3ds.json"));
        Assert.Equal(EstadoCargo.ChargePending, tds.Estado);
        Assert.EndsWith("/charges/trejsrl7scqqlxjyqtrv/redirect", tds.Url3ds, StringComparison.Ordinal);
        Assert.Null(tds.Autorizacion); // `authorization: ""` no es una autorización
        Assert.Null(tds.Referencia);

        // La re-consulta devuelve `350.0`: mismo importe que `350.00`.
        var consulta = Openpay.Interpretar(200, Fixture("consulta_tarjeta_3ds.json"));
        Assert.Equal(tds.Monto, consulta.Monto);
        Assert.Equal(tds.Url3ds, consulta.Url3ds);

        var pagado = Openpay.Interpretar(200, Fixture("cargo_tarjeta_completado.json"));
        Assert.Equal((EstadoCargo.Completed, "801585", P("350")), (pagado.Estado, pagado.Autorizacion, pagado.Monto)); // no confunde fee.amount
    }

    [Fact]
    public void InterpretaCargoFallidoConCodigoCrudo()
    {
        var fallido = Fixture("consulta_tarjeta_3ds.json").Replace("\"status\":\"charge_pending\"", "\"status\":\"failed\",\"error_code\":3004", StringComparison.Ordinal);
        var c = Openpay.Interpretar(200, fallido);
        Assert.Equal((EstadoCargo.Failed, (int?)3004), (c.Estado, c.ErrorCode));
    }

    [Fact]
    public void InterpretaErroresDeOpenpay()
    {
        var e = Assert.Throws<ErrorOpenpay>(() => Openpay.Interpretar(402, Fixture("error_tarjeta_rechazada.json")));
        Assert.Equal((402, 3001), (e.HttpCode, e.ErrorCode));
        Assert.True(e.EsRechazo && !e.EsOrdenRepetida);
        Assert.Equal("b6872a6b-cb14-40a4-aaab-5b3a475a0942", e.RequestId);
        var r = Assert.Throws<ErrorOpenpay>(() => Openpay.Interpretar(409, Fixture("error_orden_repetida.json")));
        Assert.True(r.EsOrdenRepetida && !r.EsRechazo);
        Assert.Equal(1005, Assert.Throws<ErrorOpenpay>(() => Openpay.Interpretar(404, Fixture("error_no_existe.json"))).ErrorCode);
        // Una página HTML es falla técnica, no error de Openpay.
        Assert.Throws<HttpRequestException>(() => Openpay.Interpretar(502, "<html>Bad Gateway</html>"));
        // Estado desconocido no se adivina.
        Assert.Throws<InvalidOperationException>(() => Openpay.Interpretar(200, Fixture("cargo_spei.json").Replace("in_progress", "en_el_limbo", StringComparison.Ordinal)));
    }

    [Fact]
    public void SoloSandbox()
    {
        foreach (var b in new[] { "https://sandbox-api.openpay.mx", "https://sandbox-api.openpay.mx/", "https://sandbox-api.openpay.mx/v1/" })
        {
            Assert.Equal("https://sandbox-api.openpay.mx/v1/mzdtln0bmtms6o3kck8f", Openpay.Nuevo(b, "mzdtln0bmtms6o3kck8f", "sk", NullLogger.Instance).Raiz);
        }
        foreach (var b in new[] { "https://api.openpay.mx", "http://sandbox-api.openpay.mx", "https://sandbox-api.openpay.mx.evil.com", "https://api.openpay.co", "" })
        {
            Assert.Throws<InvalidOperationException>(() => Openpay.Nuevo(b, "m1", "sk", NullLogger.Instance));
        }
        Assert.Throws<InvalidOperationException>(() => Openpay.Nuevo("https://sandbox-api.openpay.mx", "m/../x", "sk", NullLogger.Instance));
    }

    [Fact]
    public async Task HablaConOpenpayConBasicAuthYRutasCorrectas()
    {
        var servidor = new OpenpayDePrueba(Fixture("cargo_spei.json"));
        var o = Openpay.Nuevo("https://sandbox-api.openpay.mx", "merchant1", "sk_prueba", NullLogger.Instance, servidor);
        var c = await o.CrearCargo(Solicitud(new MetodoCargo.Spei()));
        Assert.Equal("trexeehgngdwetuwusdt", c.OpenpayId);
        Assert.Equal("POST /v1/merchant1/charges", servidor.Ultima);
        Assert.Equal("Basic " + Convert.ToBase64String("sk_prueba:"u8.ToArray()), servidor.Autorizacion);
        Assert.Equal("application/json", servidor.TipoContenido); // exacto, sin `; charset=utf-8` (como en Rust)
        await o.ConsultarCargo("trexeehgngdwetuwusdt");
        Assert.Equal("GET /v1/merchant1/charges/trexeehgngdwetuwusdt", servidor.Ultima);
        await Assert.ThrowsAsync<InvalidOperationException>(() => o.ConsultarCargo("../otro"));
    }

    [Fact]
    public async Task Rf_Pag_07_ListaCargosPaginadosPorFechaDeCreacion()
    {
        using var servidor = new PaginasOpenpay();
        var pasarela = Openpay.Nuevo($"https://{Openpay.HostSandbox}", "merchant1", "sk_prueba", NullLogger.Instance, servidor);
        var cargos = await pasarela.ListarCargos(new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 14));

        Assert.Equal(new[] { "0", "100" }, servidor.Offsets);
        var cargo = Assert.Single(cargos);
        Assert.Equal("PRB-1794550403d", cargo.OrderId);
        Assert.Equal(MetodoPago.Tarjeta, cargo.Metodo);
        Assert.Equal(EstadoCargo.Refunded, cargo.Cargo.Estado);
    }

    private sealed class PaginasOpenpay : HttpMessageHandler
    {
        public List<string> Offsets { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/v1/merchant1/charges", request.RequestUri!.AbsolutePath);
            var consulta = QueryHelpers.ParseQuery(request.RequestUri.Query);
            Assert.Equal("2026-11-08", consulta["creation[gte]"].ToString());
            Assert.Equal("2026-11-14", consulta["creation[lte]"].ToString());
            Assert.Equal("100", consulta["limit"].ToString());
            var offset = consulta["offset"].ToString();
            Offsets.Add(offset);
            var cargo = JsonNode.Parse(Fixture("cargo_tarjeta_completado.json"))!.AsObject();
            cargo["refund"] = new JsonObject { ["status"] = "completed", ["amount"] = 350 };
            var pagina = offset switch
            {
                "0" => Enumerable.Repeat(new JsonObject { ["status"] = "chargeback_pending" }, 100).ToArray(),
                "100" => [cargo],
                _ => throw new InvalidOperationException("Se solicitó una página inesperada"),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(pagina) });
        }
    }

    [Fact]
    public async Task LaPasarelaFalsaImitaAOpenpay()
    {
        var f = new PasarelaFalsa();
        var t = await f.CrearCargo(Solicitud(Tarjeta()));
        Assert.Equal(EstadoCargo.ChargePending, t.Estado);
        Assert.NotNull(t.Url3ds);
        Assert.True((await Assert.ThrowsAsync<ErrorOpenpay>(() => f.CrearCargo(Solicitud(new MetodoCargo.Spei())))).EsOrdenRepetida);
        Assert.True(f.FijarEstado(t.OpenpayId, EstadoCargo.Completed));
        Assert.Equal("801585", (await f.ConsultarCargo(t.OpenpayId)).Autorizacion);
        f.DeclinarTarjetas = true;
        Assert.True((await Assert.ThrowsAsync<ErrorOpenpay>(() => f.CrearCargo(Solicitud(Tarjeta()) with { OrderId = "OP-2" }))).EsRechazo);
        Assert.Equal(1005, (await Assert.ThrowsAsync<ErrorOpenpay>(() => f.ConsultarCargo("nada"))).ErrorCode);
    }

    private sealed class OpenpayDePrueba(string respuesta) : HttpMessageHandler
    {
        public string? Ultima { get; private set; }
        public string? Autorizacion { get; private set; }
        public string? TipoContenido { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Ultima = $"{request.Method} {request.RequestUri!.AbsolutePath}";
            Autorizacion = request.Headers.Authorization?.ToString();
            TipoContenido = request.Content?.Headers.ContentType?.ToString() ?? TipoContenido;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respuesta, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>RF-MOV-08: devolver deja el cargo en <c>completed</c> con su <c>refund</c> (grabado del sandbox el 1 dic 2026).</summary>
    [Theory]
    [InlineData("10.00", EstadoCargo.Refunded)]
    [InlineData("4.00", EstadoCargo.Completed)]
    public void CargoDevuelto(string devuelto, EstadoCargo esperado)
    {
        var c = Openpay.Interpretar(200, """{"id":"trqe1jey5eqrpdsaj1xm","status":"completed","amount":10.0,"method":"card","refund":{"status":"completed","amount":DEVUELTO,"transaction_type":"refund"}}"""
            .Replace("DEVUELTO", devuelto, StringComparison.Ordinal));
        Assert.Equal(esperado, c.Estado);
    }
}
