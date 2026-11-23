using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Trabajos;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>Administración de la cola (portadas de trabajos_admin.rs y de core/trabajos.rs).</summary>
[Trait("Category", "Integracion")]
public sealed class TrabajosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    [Fact]
    public void SoloUnFallidoSeReintentaODescarta()
    {
        foreach (var accion in new AccionTrabajo[] { new AccionTrabajo.Reintentar(), new AccionTrabajo.Descartar("correo inexistente") })
        {
            EstadoTrabajo.Fallido.Validar(accion);
            foreach (var e in Enum.GetValues<EstadoTrabajo>().Where(e => e != EstadoTrabajo.Fallido))
            {
                Assert.Throws<TransicionInvalida>(() => e.Validar(accion));
            }
        }
        Assert.Equal("motivo", Assert.Throws<Validacion>(() => EstadoTrabajo.Fallido.Validar(new AccionTrabajo.Descartar("  "))).Campo);
    }

    /// <summary>Un trabajo fallido (agotó intentos) del tipo dado, sembrado como dueño.</summary>
    private static async Task<long> Fallido()
    {
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        return await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO auditoria.cola_trabajo (tipo, payload, intentos, max_intentos, ultimo_error)
            VALUES ('prueba_fallida', '{"tipo":"prueba_fallida"}', 5, 5, 'falló') RETURNING trabajo_id
            """);
    }

    [Fact]
    public async Task ElAdministradorReintentaYDescartaFallidos()
    {
        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Ventanilla);
        Assert.Equal(HttpStatusCode.Forbidden, (await ven.GetAsync(U("/api/v1/trabajos"))).StatusCode);

        var uno = await Fallido();
        var r = JsonElement.Parse(await adm.GetStringAsync(U("/api/v1/trabajos?estado=fallido&tipo=prueba_fallida&por_pagina=100")));
        Assert.Contains(r.GetProperty("elementos").EnumerateArray(), t => t.GetProperty("id").GetInt64() == uno && t.GetProperty("estado").GetString() == "fallido");
        Assert.All(r.GetProperty("elementos").EnumerateArray(), t => Assert.False(t.TryGetProperty("payload", out _)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await adm.GetAsync(U("/api/v1/trabajos?estado=raro"))).StatusCode);
        var resumen = JsonElement.Parse(await adm.GetStringAsync(U("/api/v1/trabajos/resumen")));
        Assert.True(resumen.GetProperty("fallido").GetInt64() >= 1);
        Assert.True(resumen.TryGetProperty("en_curso", out _));

        Assert.Equal(HttpStatusCode.NoContent, (await adm.PostAsync(U($"/api/v1/trabajos/{uno}/reintentar"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adm.PostAsync(U($"/api/v1/trabajos/{uno}/reintentar"), null)).StatusCode); // ya no está fallido

        var dos = await Fallido();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await adm.PostAsJsonAsync(U($"/api/v1/trabajos/{dos}/descartar"), new { motivo = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adm.PostAsJsonAsync(U($"/api/v1/trabajos/{dos}/descartar"), new { motivo = "Correo inexistente" })).StatusCode);
        var descartado = JsonElement.Parse(await adm.GetStringAsync(U("/api/v1/trabajos?estado=descartado&tipo=prueba_fallida&por_pagina=100")))
            .GetProperty("elementos").EnumerateArray().Single(t => t.GetProperty("id").GetInt64() == dos);
        Assert.Equal("Correo inexistente", descartado.GetProperty("motivo_descarte").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await adm.PostAsync(U("/api/v1/trabajos/999999999/reintentar"), null)).StatusCode);
    }
}
