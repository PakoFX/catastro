using System.Net;
using System.Net.Http.Json;
using Catastro.Api.Dominio.Cuentas;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Microsoft.Extensions.DependencyInjection;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// RF-CTA-05 (#212): la CURP del registro se confirma con RENAPO desde la cola. Lo que RENAPO niega no se
/// valida; un proveedor caído deja la CURP sin confirmar y nunca pisa una respuesta real.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class RenapoPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    /// <summary>RENAPO a la medida de la prueba: responde lo que se le pida, o truena como un proveedor caído.</summary>
    private sealed class RenapoFijo(Func<RespuestaRenapo> responder) : IValidadorCurp
    {
        public string Proveedor => "prueba";

        public Task<ConsultaRenapo> Consultar(Curp curp, string nombreDeclarado, CancellationToken ct = default) =>
            Task.FromResult(new ConsultaRenapo(responder(), "req-prueba", $$"""{"curp":"{{curp.Valor}}"}"""));
    }

    private static RenapoFijo Responde(RespuestaRenapo r) => new(() => r);

    private static RenapoFijo Caido() => new(() => throw new HttpRequestException("didit respondió 503", null, HttpStatusCode.ServiceUnavailable));

    private Task Consultar(UsuarioId u, IValidadorCurp renapo) =>
        new ManejadorConsultarCurp(api.Services.GetRequiredService<PgSistema>(), renapo).Ejecutar(new ConsultarCurp(u.Valor), CancellationToken.None);

    /// <summary>Ciudadano sin identidad probada, con su solicitud enviada al Gestor.</summary>
    private static async Task<(UsuarioId Id, string Curp)> PorValidar()
    {
        var u = await Escenario.Usuario(Rol.Ciudadano);
        await Escenario.Sql(
            """
            UPDATE seguridad.usuario SET identidad_probada = false WHERE usuario_id = @u;
            INSERT INTO seguridad.validacion_identidad (usuario_id, estado) VALUES (@u, 'por_revisar');
            """,
            new { u = u.Valor });
        var curp = await Escenario.Escalar<string>(
            "SELECT p.curp FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = @u", new { u = u.Valor });
        return (u, curp);
    }

    private static Task<string?> Resultado(string curp) =>
        Escenario.Escalar<string?>("SELECT resultado FROM seguridad.consulta_curp WHERE curp = @curp", new { curp });

    private static Task<long> Llamadas(string curp, string resultado) =>
        Escenario.Escalar<long>(
            "SELECT count(*) FROM tramites.validacion_externa WHERE operacion = 'curp' AND respuesta->>'curp' = @curp AND resultado = @resultado",
            new { curp, resultado });

    private async Task<(ServicioIdentidad Servicio, Contexto Gestor)> Gestor()
    {
        var g = await Escenario.Usuario(Rol.Gestor);
        var servicio = new ServicioIdentidad(
            api.Pg, api.Services.GetRequiredService<IArchivos>(), api.Services.GetRequiredService<Configuracion>(), api.Services.GetRequiredService<IReloj>());
        return (servicio, new Contexto(new Actor(g, await Escenario.PersonaDe(g), Rol.Gestor), Guid.CreateVersion7()));
    }

    [Fact]
    public async Task Rf_Cta_05_ElRegistroEncolaLaConsultaDeCurp()
    {
        using var http = api.CreateClient();
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        var r = await http.PostAsJsonAsync(new Uri("/api/v1/cuentas", UriKind.Relative), new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp = Escenario.CurpUnica().Valor,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = "una-contrasena-larga",
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var usuario = await Escenario.Escalar<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo", new { correo });
        Assert.Equal(1, await Escenario.Escalar<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'consultar_curp' AND (payload->>'usuario_id')::bigint = @usuario",
            new { usuario }));
    }

    [Fact]
    public async Task Rf_Cta_05_LaCurpQueCoincideQuedaVerificada()
    {
        var (u, curp) = await PorValidar();
        await Consultar(u, Responde(new RespuestaRenapo.Coincide()));

        Assert.Equal("coincide", await Resultado(curp));
        Assert.Equal(1, await Llamadas(curp, "coincide"));
        Assert.True(await Escenario.Escalar<bool>(
            "SELECT curp_verificada_en IS NOT NULL FROM padron.persona WHERE curp = @curp", new { curp }));
        var (servicio, gestor) = await Gestor();
        Assert.Equal("coincide", (await servicio.Detalle(gestor, u.Valor, CancellationToken.None)).Renapo);
        var d = await servicio.Decidir(gestor, u.Valor, "valida", "Revisé la INE en ventanilla", (await servicio.Detalle(gestor, u.Valor, CancellationToken.None)).Revision, CancellationToken.None);
        Assert.Equal("validada", d.Resumen.Estado);
    }

    [Theory]
    [InlineData("no_encontrada")]
    [InlineData("dada_de_baja")]
    public async Task Rf_Cta_05_LaCurpQueRenapoNiegaNoSeValida(string resultado)
    {
        var (u, curp) = await PorValidar();
        await Consultar(u, Responde(resultado == "no_encontrada" ? new RespuestaRenapo.NoEncontrada() : new RespuestaRenapo.DadaDeBaja()));

        Assert.Equal(resultado, await Resultado(curp));
        var (servicio, gestor) = await Gestor();
        Assert.Equal(resultado, (await servicio.Detalle(gestor, u.Valor, CancellationToken.None)).Renapo);
        var e = await Assert.ThrowsAsync<Conflicto>(async () => await servicio.Decidir(gestor, u.Valor, "valida", "Revisé la INE en ventanilla", (await servicio.Detalle(gestor, u.Valor, CancellationToken.None)).Revision, CancellationToken.None));
        Assert.Contains("RENAPO", e.Message, StringComparison.Ordinal);
        Assert.False(await Escenario.Escalar<bool>("SELECT identidad_probada FROM seguridad.usuario WHERE usuario_id = @u", new { u = u.Valor }));
        // Pedir corrección sí se puede: la persona revisa su CURP.
        var d = await servicio.Decidir(gestor, u.Valor, "observa", "Tu CURP no aparece en RENAPO", (await servicio.Detalle(gestor, u.Valor, CancellationToken.None)).Revision, CancellationToken.None);
        Assert.Equal("observada", d.Resumen.Estado);
    }

    /// <summary>Un nombre distinto no bloquea: lo decide el Gestor con la identificación.</summary>
    [Fact]
    public async Task Rf_Cta_05_UnNombreDistintoLoDecideElGestor()
    {
        var (u, curp) = await PorValidar();
        await Consultar(u, Responde(new RespuestaRenapo.NombreDistinto()));

        Assert.Equal("nombre_distinto", await Resultado(curp));
        Assert.False(await Escenario.Escalar<bool>(
            "SELECT curp_verificada_en IS NOT NULL FROM padron.persona WHERE curp = @curp", new { curp }));
        var (servicio, gestor) = await Gestor();
        Assert.Equal("validada", (await servicio.Decidir(gestor, u.Valor, "valida", "El nombre de la INE es el correcto", (await servicio.Detalle(gestor, u.Valor, CancellationToken.None)).Revision, CancellationToken.None)).Resumen.Estado);
    }

    /// <summary>
    /// ERS §9.2: si el proveedor no responde, la cola reintenta (el manejador lanza) y la CURP queda sin confirmar,
    /// sin bloquear. Una falla posterior nunca pisa lo que RENAPO ya respondió.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_05_UnProveedorCaidoNoBloqueaNiPisaLaRespuesta()
    {
        var (u, curp) = await PorValidar();

        await Assert.ThrowsAsync<HttpRequestException>(() => Consultar(u, Caido()));
        Assert.Equal("sin_respuesta", await Resultado(curp));
        Assert.Equal(1, await Escenario.Escalar<long>(
            """
            SELECT count(*) FROM tramites.validacion_externa v JOIN padron.persona p USING (persona_id)
             WHERE p.curp = @curp AND v.operacion = 'curp' AND v.resultado = 'error'
            """,
            new { curp }));

        await Consultar(u, Responde(new RespuestaRenapo.NoEncontrada()));
        Assert.Equal("no_encontrada", await Resultado(curp));
        await Assert.ThrowsAsync<HttpRequestException>(() => Consultar(u, Caido()));
        Assert.Equal("no_encontrada", await Resultado(curp));
    }

    /// <summary>La red de la base: tampoco se prueba la identidad directo con <c>probar_identidad</c>.</summary>
    [Fact]
    public async Task Rf_Cta_05_LaBaseNoPruebaUnaCurpQueRenapoNiega()
    {
        var (u, _) = await PorValidar();
        await Consultar(u, Responde(new RespuestaRenapo.NoEncontrada()));
        var (_, gestor) = await Gestor();
        await using var tx = await api.Pg.Iniciar(gestor);
        Assert.Contains("RENAPO", await tx.ProbarIdentidad(u), StringComparison.Ordinal);
    }

    [Fact]
    public void Rf_Cta_05_SinDiditSeUsaElDoble()
    {
        Assert.Equal("falso", api.Services.GetRequiredService<IValidadorCurp>().Proveedor);
        Assert.Contains(api.Services.GetServices<Trabajos.IManejadorTrabajo>(), m => m.Tipo == "consultar_curp");
    }
}
