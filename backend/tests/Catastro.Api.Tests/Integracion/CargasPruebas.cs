using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// DIO-6: la subida de un documento del expediente registra primero su intención de carga (<c>limpiar_archivo</c>,
/// el mismo trabajo de «Mi identidad»). Si falla después de guardar el archivo, se borra de inmediato y, si eso no
/// alcanza (la API se cae), lo borra el trabajo porque ninguna fila lo usa.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class CargasPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static readonly byte[] Pdf = "%PDF-1.4\n% prueba\n"u8.ToArray();

    /// <summary>Guarda el archivo y luego falla, como si la conexión se cortara antes de responder.</summary>
    private sealed class FallaDespuesDeGuardar(IArchivos real) : IArchivos
    {
        public async Task Guardar(string llave, string mime, byte[] datos, CancellationToken ct = default)
        {
            await real.Guardar(llave, mime, datos, ct);
            throw new IOException("se cortó la conexión después de guardar");
        }

        public Task<bool> Existe(string llave, CancellationToken ct = default) => real.Existe(llave, ct);

        public Task<byte[]> Leer(string llave, CancellationToken ct = default) => real.Leer(llave, ct);

        public Task Borrar(string llave, CancellationToken ct = default) => real.Borrar(llave, ct);
    }

    [Fact]
    public async Task Dio_6_UnaCargaFallidaNoDejaArchivosSinFila()
    {
        var archivos = api.Services.GetRequiredService<IArchivos>();
        var limpiar = new ManejadorLimpiarArchivo(api.Fuente, archivos);
        var (ca, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var persona = await Escenario.PersonaDe(usuario);
        var (_, predio) = await Escenario.Predio(persona);
        var r = await ca.PostAsync(new Uri("/api/v1/tramites", UriKind.Relative), JsonContent.Create(new { tipo = "cedula", predio }));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var folio = JsonElement.Parse(await r.Content.ReadAsStringAsync()).GetProperty("folio").GetString()!;
        var ctx = new Contexto(new Actor(usuario, persona, Rol.Ciudadano), Guid.CreateVersion7());

        // Como dueño de la base: la cola y los documentos tienen RLS.
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        async Task<string[]> Intenciones() => [.. await c.QueryAsync<string>(
            "SELECT payload->>'llave' FROM auditoria.cola_trabajo WHERE tipo = 'limpiar_archivo' AND payload->>'llave' LIKE @prefijo ORDER BY trabajo_id",
            new { prefijo = $"tramites/{folio}/%" })];
        Task<bool> Registrado(string llave) => c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM tramites.documento WHERE storage_key = @llave)", new { llave });

        // Falla después de subir: el error llega al cliente, el archivo se borra y no queda fila.
        await Assert.ThrowsAsync<IOException>(() => ServicioTramites.SubirDocumento(api.Pg, new FallaDespuesDeGuardar(archivos), ctx, folio, "ESCRITURA", Pdf));
        var fallida = Assert.Single(await Intenciones());
        Assert.False(await archivos.Existe(fallida));
        Assert.False(await Registrado(fallida));
        // La intención se programa para después, no para ya.
        Assert.True(await c.ExecuteScalarAsync<bool>(
            "SELECT ejecutar_en > now() FROM auditoria.cola_trabajo WHERE tipo = 'limpiar_archivo' AND payload->>'llave' = @fallida", new { fallida }));

        // Si el borrado inmediato no alcanzó (se cayó la API), el trabajo encuentra el archivo sin fila y lo borra.
        await archivos.Guardar(fallida, "application/pdf", Pdf);
        await limpiar.Ejecutar(new LimpiarArchivo(fallida), CancellationToken.None);
        Assert.False(await archivos.Existe(fallida));

        // Una carga normal: el mismo trabajo no toca el archivo, porque ya tiene su fila.
        await ServicioTramites.SubirDocumento(api.Pg, archivos, ctx, folio, "ESCRITURA", Pdf);
        var buena = (await Intenciones()).Last();
        Assert.NotEqual(fallida, buena);
        Assert.True(await Registrado(buena));
        await limpiar.Ejecutar(new LimpiarArchivo(buena), CancellationToken.None);
        Assert.True(await archivos.Existe(buena));
    }
}
