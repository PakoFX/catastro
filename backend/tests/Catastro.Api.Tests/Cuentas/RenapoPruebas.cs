using System.Net;
using System.Text;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;

namespace Catastro.Api.Tests.Cuentas;

/// <summary>RF-CTA-05 (#212): el adaptador de Didit y el doble de RENAPO, sin red (<c>tests/fixtures/didit/</c>).</summary>
public class RenapoPruebas
{
    private static string Fixture(string nombre)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, "tests", "fixtures", "didit", nombre);
            if (File.Exists(ruta))
            {
                return File.ReadAllText(ruta);
            }
        }
        throw new FileNotFoundException(nombre);
    }

    [Theory]
    [InlineData("coincide.json", "coincide")]
    [InlineData("sandbox.json", "coincide")]
    [InlineData("nombre_distinto.json", "nombre_distinto")]
    [InlineData("no_encontrada.json", "no_encontrada")]
    [InlineData("dada_de_baja.json", "dada_de_baja")]
    public void Rf_Cta_05_InterpretaLaRespuestaDeDidit(string fixture, string esperado)
    {
        var crudo = Fixture(fixture);
        var r = RenapoDidit.Interpretar(crudo);
        Assert.Equal(esperado, r.Respuesta.Clave);
        Assert.True(Guid.TryParse(r.RequestId, out _), r.RequestId); // el request_id de Didit queda para rastrear la consulta
        Assert.Equal(crudo, r.Crudo);
    }

    /// <summary>Un registro caído no es «no existe»: es excepción y la cola reintenta (ERS §9.2).</summary>
    [Fact]
    public void Rf_Cta_05_RegistroCaidoEsExcepcion()
    {
        Assert.Throws<HttpRequestException>(() => RenapoDidit.Interpretar(Fixture("registro_caido.json")));
        Assert.Throws<HttpRequestException>(() => RenapoDidit.Interpretar("""{"request_id":"x","database_validation":{"match_type":null}}"""));
    }

    [Fact]
    public void Rf_Cta_05_SoloLoQueRenapoNiegaRechaza()
    {
        Assert.True(new RespuestaRenapo.NoEncontrada().Rechaza);
        Assert.True(new RespuestaRenapo.DadaDeBaja().Rechaza);
        Assert.False(new RespuestaRenapo.NombreDistinto().Rechaza);
        Assert.False(new RespuestaRenapo.Coincide().Rechaza);
    }

    private sealed class Grabador(HttpStatusCode estado, string cuerpo) : HttpMessageHandler
    {
        public HttpRequestMessage? Pedido { get; private set; }

        public string? Enviado { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Pedido = request;
            Enviado = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(estado) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task Rf_Cta_05_PideSoloElNumeroConLaLlaveEnElEncabezado()
    {
        var g = new Grabador(HttpStatusCode.OK, Fixture("coincide.json"));
        var didit = new RenapoDidit(new HttpClient(g) { BaseAddress = new Uri("https://verification.didit.me/") }, "sk_test_prueba");
        var curp = Curp.Nueva(RenapoFalso.OtroNombre);

        var r = await didit.Consultar(curp, "Ana Pérez López");

        Assert.IsType<RespuestaRenapo.Coincide>(r.Respuesta);
        Assert.Equal(HttpMethod.Post, g.Pedido!.Method);
        Assert.Equal("https://verification.didit.me/v3/database-validation/", g.Pedido.RequestUri!.ToString());
        Assert.Equal("sk_test_prueba", Assert.Single(g.Pedido.Headers.GetValues("x-api-key")));
        var cuerpo = JsonElement.Parse(g.Enviado!);
        Assert.Equal("MEX", cuerpo.GetProperty("issuing_state").GetString());
        Assert.Equal(curp.Valor, cuerpo.GetProperty("identification_number").GetString());
        Assert.Equal("Ana Pérez López", cuerpo.GetProperty("full_name").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Rf_Cta_05_UnErrorDelProveedorEsExcepcion(HttpStatusCode estado)
    {
        var didit = new RenapoDidit(new HttpClient(new Grabador(estado, """{"detail":"x"}""")) { BaseAddress = new Uri("https://verification.didit.me/") }, "sk_test_prueba");
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => didit.Consultar(Curp.Nueva(RenapoFalso.NoExiste), "Ana"));
        Assert.Equal(estado, e.StatusCode);
    }

    [Fact]
    public async Task Rf_Cta_05_ElDobleReproduceCadaRespuesta()
    {
        var falso = new RenapoFalso();
        Assert.IsType<RespuestaRenapo.NoEncontrada>((await falso.Consultar(Curp.Nueva(RenapoFalso.NoExiste), "x")).Respuesta);
        Assert.IsType<RespuestaRenapo.DadaDeBaja>((await falso.Consultar(Curp.Nueva(RenapoFalso.DeBaja), "x")).Respuesta);
        Assert.IsType<RespuestaRenapo.NombreDistinto>((await falso.Consultar(Curp.Nueva(RenapoFalso.OtroNombre), "x")).Respuesta);
        Assert.IsType<RespuestaRenapo.Coincide>((await falso.Consultar(Curp.Nueva("PEPA900101HVZRRN05"), "x")).Respuesta);
        await Assert.ThrowsAsync<TaskCanceledException>(() => falso.Consultar(Curp.Nueva(RenapoFalso.SinRespuesta), "x"));
    }
}
