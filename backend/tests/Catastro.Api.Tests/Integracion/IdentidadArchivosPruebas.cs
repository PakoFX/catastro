using Catastro.Api.Dominio.Cuentas;
using Catastro.Api.Infra;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Microsoft.Extensions.DependencyInjection;

namespace Catastro.Api.Tests.Integracion;

/// <summary>RF-MOR-01 (CES-11): una carga de «Mi identidad» que falla no deja el archivo huérfano.</summary>
[Trait("Category", "Integracion")]
public sealed class IdentidadArchivosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static readonly byte[] Pdf = "%PDF-1.4 x"u8.ToArray();

    /// <summary>Almacenamiento simulado: guarda en memoria y, al guardar, deja que la prueba cambie la base.</summary>
    private sealed class ArchivosConEfecto(Func<Task> alGuardar) : IArchivos
    {
        public ArchivosEnMemoria Memoria { get; } = new();

        public List<string> Guardadas { get; } = [];

        public async Task Guardar(string llave, string mime, byte[] datos, CancellationToken ct = default)
        {
            await Memoria.Guardar(llave, mime, datos, ct);
            Guardadas.Add(llave);
            await alGuardar();
        }

        public Task<bool> Existe(string llave, CancellationToken ct = default) => Memoria.Existe(llave, ct);

        public Task<byte[]> Leer(string llave, CancellationToken ct = default) => Memoria.Leer(llave, ct);

        public Task Borrar(string llave, CancellationToken ct = default) => Memoria.Borrar(llave, ct);
    }

    private ServicioIdentidad Servicio(IArchivos archivos) => new(
        api.Pg, archivos, api.Services.GetRequiredService<Configuracion>(), api.Services.GetRequiredService<IReloj>());

    private static async Task<Contexto> Ciudadano()
    {
        var u = await Escenario.Usuario(Rol.Ciudadano);
        // Cuenta provisional: aún tiene que probar su identidad con la INE.
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = false WHERE usuario_id = @u", new { u = u.Valor });
        return new Contexto(new Actor(u, await Escenario.PersonaDe(u), Rol.Ciudadano), Guid.CreateVersion7());
    }

    [Fact]
    public async Task FalloDespuesDeSubirBorraElArchivoYQuedaLaLimpieza()
    {
        var ctx = await Ciudadano();
        var u = ctx.Actor!.UsuarioId;
        // Mientras se sube, un Gestor valida la identidad en ventanilla: la segunda revisión falla.
        var archivos = new ArchivosConEfecto(() => Escenario.Sql(
            "UPDATE seguridad.usuario SET identidad_probada = true WHERE usuario_id = @u", new { u = u.Valor }));

        await Assert.ThrowsAsync<Conflicto>(() => Servicio(archivos).Subir(ctx, "INE", Pdf, CancellationToken.None));

        var llave = Assert.Single(archivos.Guardadas);
        Assert.False(await archivos.Existe(llave));
        Assert.Equal(0L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM seguridad.documento_identidad WHERE usuario_id = @u", new { u = u.Valor }));
        // La intención quedó antes de subir, por si la API se hubiera caído a la mitad.
        Assert.Equal(1L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'limpiar_archivo' AND payload->>'llave' = @llave AND ejecutar_en > now()",
            new { llave }));
    }

    [Fact]
    public async Task LaLimpiezaSoloBorraLoQueNingunaFilaUsa()
    {
        var ctx = await Ciudadano();
        var archivos = new ArchivosConEfecto(() => Task.CompletedTask);
        await Servicio(archivos).Subir(ctx, "INE", Pdf, CancellationToken.None);
        var subida = Assert.Single(archivos.Guardadas);

        // Lo que dejó una API caída entre subir y confirmar: objeto sin fila.
        var huerfana = $"identidades/{ctx.Actor!.UsuarioId}/{Guid.CreateVersion7()}.pdf";
        await archivos.Memoria.Guardar(huerfana, "application/pdf", Pdf);

        // El worker corre con la conexión de la API (con RLS y sin usuario): igual ve qué está en uso.
        var limpiar = new ManejadorLimpiarArchivo(api.Fuente, archivos);
        await limpiar.Ejecutar(new LimpiarArchivo(subida), CancellationToken.None);
        await limpiar.Ejecutar(new LimpiarArchivo(huerfana), CancellationToken.None);
        await limpiar.Ejecutar(new LimpiarArchivo(huerfana), CancellationToken.None); // reintento: no falla

        Assert.True(await archivos.Existe(subida));
        Assert.False(await archivos.Existe(huerfana));
    }

    [Fact]
    public async Task MiIdentidadMuestraLosDatosDeLaCuenta()
    {
        // #919: «Mi identidad» enseña nombre, CURP, RFC, correo y celular, y si ya se verificaron.
        var ctx = await Ciudadano();
        var u = ctx.Actor!.UsuarioId;
        await Escenario.Sql("UPDATE seguridad.usuario SET celular_verificado_en = NULL WHERE usuario_id = @u", new { u = u.Valor });

        var mia = await Servicio(new ArchivosEnMemoria()).Mia(ctx, CancellationToken.None);

        var esperada = await Escenario.Escalar<string>(
            "SELECT p.curp::text FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = @u", new { u = u.Valor });
        Assert.Equal("Prueba Integración", mia.Datos.Nombre);
        Assert.Equal(esperada, mia.Datos.Curp);
        Assert.Null(mia.Datos.Rfc);
        Assert.Null(mia.Datos.Representante);
        Assert.StartsWith("prueba-", mia.Datos.Correo, StringComparison.Ordinal);
        Assert.True(mia.Datos.CorreoVerificado);
        Assert.Equal("+522291234567", mia.Datos.Celular);
        Assert.False(mia.Datos.CelularVerificado);
    }
}
