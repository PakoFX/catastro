using System.Net;
using System.Text.Json;
using Catastro.Api.Auditoria;
using Catastro.Api.Infra;
using Catastro.Api.Sesiones;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

[Trait("Category", "Integracion")]
public sealed class VerificadorPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    [Fact]
    public async Task Rf45_LimitaPorIpYAuditaSoloLasConsultasAdmitidasEnBd()
    {
        const string caddy = "10.253.244.2";
        const string ip = "203.0.113.7";
        using var logs = new LogsDePrueba();
        await using var conProxy = api.WithWebHostBuilder(b =>
        {
            OrigenHttpDePrueba.Configurar(b, caddy, caddy);
            b.ConfigureTestServices(s => s.AddSingleton<ILogger<ObservadorLog>>(new Logger<ObservadorLog>(logs)));
        });
        using var http = conProxy.CreateClient();
        var admitidos = new List<Guid>();
        var solicitudesAdmitidas = new List<Guid>();
        for (var i = 0; i < LimitePorIp.MaxVerificaciones; i++)
        {
            var uuid = Guid.CreateVersion7();
            using var consulta = await Consultar(http, uuid, ip);
            Assert.Equal(HttpStatusCode.NotFound, consulta.StatusCode);
            admitidos.Add(uuid);
            solicitudesAdmitidas.Add(Guid.Parse(consulta.Headers.GetValues(SolicitudId.Encabezado).Single()));
        }

        var rechazado = Guid.CreateVersion7();
        using var rechazo = await Consultar(http, rechazado, "::ffff:203.0.113.7");
        Assert.Equal(HttpStatusCode.TooManyRequests, rechazo.StatusCode);
        Assert.Equal("application/problem+json", rechazo.Content.Headers.ContentType?.MediaType);
        using var problema = JsonDocument.Parse(await rechazo.Content.ReadAsStringAsync());
        Assert.Equal(429, problema.RootElement.GetProperty("status").GetInt32());
        Assert.Contains("espera", problema.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.NotNull(rechazo.Headers.RetryAfter?.Delta);
        Assert.InRange(rechazo.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        var solicitudRechazada = Guid.Parse(rechazo.Headers.GetValues(SolicitudId.Encabezado).Single());

        using var otraIpv4 = await Consultar(http, Guid.CreateVersion7(), "203.0.113.8");
        using var ipv6 = await Consultar(http, Guid.CreateVersion7(), "2001:db8::7");
        Assert.Equal(HttpStatusCode.NotFound, otraIpv4.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, ipv6.StatusCode);

        // StopAsync vacía la cola. Las comprobaciones de ausencia no dependen de una pausa arbitraria.
        await conProxy.Services.GetRequiredService<ObservadorBd>().StopAsync(CancellationToken.None);
        await using var bd = new NpgsqlConnection(Entorno.CadenaNpgsql(
            Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        await bd.OpenAsync();
        Assert.Equal(LimitePorIp.MaxVerificaciones, await bd.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.verificacion_qr WHERE uuid_consultado = ANY(@uuids) AND resultado = 'no_existe' AND ip_hash IS NOT NULL",
            new { uuids = admitidos.ToArray() }));
        Assert.Equal(LimitePorIp.MaxVerificaciones, await bd.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.registro_solicitud WHERE request_id = ANY(@ids) AND estado = 404 AND ip = CAST(@ip AS inet)",
            new { ids = solicitudesAdmitidas.ToArray(), ip }));
        Assert.Equal(0, await bd.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.verificacion_qr WHERE uuid_consultado = @rechazado", new { rechazado }));
        Assert.Equal(0, await bd.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.registro_solicitud WHERE request_id = @solicitudRechazada", new { solicitudRechazada }));
        Assert.Contains(logs.Lineas, linea =>
            linea.Texto.Contains(solicitudRechazada.ToString(), StringComparison.Ordinal)
            && linea.Texto.Contains(" -> 429 ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, "10.253.244.2")]
    [InlineData("10.253.244.3", "10.253.244.2")]
    [InlineData("::1", null)]
    public async Task Rf45_NoTomaLaIpDeUnaCabeceraSinElProxyConfigurado(string? origen, string? caddy)
    {
        await using var servidor = api.WithWebHostBuilder(b => OrigenHttpDePrueba.Configurar(b, origen, caddy));
        using var primerCliente = servidor.CreateClient();
        using var segundoCliente = servidor.CreateClient();

        for (var i = 0; i < LimitePorIp.MaxVerificaciones; i++)
        {
            using var consulta = await Consultar(primerCliente, Guid.CreateVersion7(), $"2001:db8::{i + 1}");
            Assert.Equal(HttpStatusCode.NotFound, consulta.StatusCode);
        }

        using var rechazo = await Consultar(segundoCliente, Guid.CreateVersion7(), "203.0.113.7");
        Assert.Equal(HttpStatusCode.TooManyRequests, rechazo.StatusCode);
    }

    [Fact]
    public async Task Rf45_LimitaTambienUnaConexionIpv6Directa()
    {
        await using var servidor = api.WithWebHostBuilder(b => OrigenHttpDePrueba.Configurar(b, "2001:db8::7", null));
        using var http = servidor.CreateClient();
        for (var i = 0; i < LimitePorIp.MaxVerificaciones; i++)
        {
            using var consulta = await Consultar(http, Guid.CreateVersion7());
            Assert.Equal(HttpStatusCode.NotFound, consulta.StatusCode);
        }
        using var rechazo = await Consultar(http, Guid.CreateVersion7());
        Assert.Equal(HttpStatusCode.TooManyRequests, rechazo.StatusCode);
    }

    private static async Task<HttpResponseMessage> Consultar(HttpClient http, Guid uuid, string? reenviada = null)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/v1/verificar/{uuid}", UriKind.Relative));
        if (reenviada is not null)
        {
            solicitud.Headers.Add("X-Forwarded-For", reenviada);
        }
        return await http.SendAsync(solicitud);
    }
}

/// <summary>TestServer no tiene conexión de red. Permite simular el origen que vería Kestrel.</summary>
internal sealed class OrigenHttpDePrueba(IPAddress? origen) : IStartupFilter
{
    public static void Configurar(IWebHostBuilder b, string? origen, string? caddy)
    {
        b.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["CADDY_PROXY_IP"] = caddy }));
        b.ConfigureTestServices(s => s.AddSingleton<IStartupFilter>(
            new OrigenHttpDePrueba(origen is null ? null : IPAddress.Parse(origen))));
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((HttpContext http, RequestDelegate siguiente) =>
        {
            http.Connection.RemoteIpAddress = origen;
            return siguiente(http);
        });
        next(app);
    };
}
