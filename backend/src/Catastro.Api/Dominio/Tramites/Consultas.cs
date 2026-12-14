using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>Abre una consulta: con <c>folio</c>, sobre ese trámite (la atiende su Gestor); sin él, general (se reparte).</summary>
public sealed record NuevaConsulta(string? Folio, string? Texto);

/// <summary>Un mensaje más. Solo el Gestor manda <c>enlace</c>, y solo a una pantalla del portal.</summary>
public sealed record NuevoMensajeConsulta(string? Texto, string? Enlace);

/// <summary>El Gestor cierra la consulta con una nota opcional.</summary>
public sealed record CierreConsulta(string? Nota);

/// <param name="Autor">Para el personal, el nombre; para el ciudadano, «Tú» o «Gestor del Catastro».</param>
public sealed record MensajeConsulta(long Id, bool DelPersonal, string Autor, string Texto, string? Enlace, DateTimeOffset CreadoEn);

/// <summary>Una consulta en la lista.</summary>
/// <param name="Folio">El trámite de la consulta; <c>null</c> = consulta general.</param>
/// <param name="Solicitante">Quién pregunta (solo para el personal).</param>
/// <param name="Gestor">Quién la atiende (solo para el personal); <c>null</c> = libre.</param>
/// <param name="Mia">La atiende el Gestor que pregunta, o está libre y la puede tomar.</param>
/// <param name="EsperaGestor">El último mensaje es del ciudadano: le toca contestar al Gestor.</param>
/// <param name="DiasSinRespuesta">Días hábiles que lleva esperando respuesta (si la espera).</param>
/// <param name="Atrasada">Pasó el plazo de respuesta (<see cref="ReglasConsulta.DiasRespuesta"/> días hábiles).</param>
/// <param name="MensajesRestantes">Cuántos mensajes más puede mandar el ciudadano.</param>
public sealed record ResumenConsulta(
    long Id, string? Folio, TipoTramite? Tipo, string Estado, string? Solicitante, string? Gestor, bool Mia,
    DateTimeOffset CreadaEn, DateTimeOffset? CerradaEn, string? NotaCierre, bool EsperaGestor, DateTimeOffset UltimoEn,
    int? DiasSinRespuesta, bool Atrasada, int MensajesRestantes);

/// <summary>La consulta con su conversación.</summary>
public sealed record Consulta(
    long Id, string? Folio, TipoTramite? Tipo, string Estado, string? Solicitante, string? Gestor, bool Mia,
    DateTimeOffset CreadaEn, DateTimeOffset? CerradaEn, string? NotaCierre, bool EsperaGestor, DateTimeOffset UltimoEn,
    int? DiasSinRespuesta, bool Atrasada, int MensajesRestantes, IReadOnlyList<MensajeConsulta> Mensajes);

/// <summary>#923 (RF-CAS-07): «Hablar con un Gestor».</summary>
public sealed class ConsultasModulo : IModulo
{
    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioConsultas>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/consultas").WithTags("tramites");
        g.MapGet("", Listar).WithName("consultas")
            .WithSummary("RF-CAS-07 (#923): el ciudadano ve sus consultas; el Gestor, las que atiende y las libres; el Director y el Administrador, todas. Abiertas primero.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("", Abrir).WithName("abrir_consulta")
            .WithSummary("RF-CAS-07 (#923): el ciudadano con la identidad probada abre una consulta sobre un trámite suyo que ya está en revisión (#956: ya no hay consultas generales).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/{id:long}", Ver).WithName("consulta")
            .WithSummary("RF-CAS-07 (#923): la consulta con su conversación.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/{id:long}/mensajes", Escribir).WithName("escribir_consulta")
            .WithSummary("RF-CAS-07 (#923): un mensaje más. El ciudadano escribe por turnos y hasta 5 veces; el Gestor que la atiende contesta (y se queda con una libre).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/{id:long}/cierre", Cerrar).WithName("cerrar_consulta")
            .WithSummary("RF-CAS-07 (#923): el Gestor que la atiende la da por resuelta, con nota opcional.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Ok<IReadOnlyList<ResumenConsulta>>> Listar(bool? abiertas, Sesion s, ServicioConsultas c, CancellationToken ct) =>
        TypedResults.Ok(await c.Listar(s.Ctx, abiertas ?? false, ct));

    private static async Task<Created<Consulta>> Abrir(NuevaConsulta n, Sesion s, ServicioConsultas c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(n);
        var consulta = await c.Abrir(s.Ctx, n.Folio, n.Texto, ct);
        return TypedResults.Created($"/api/v1/consultas/{consulta.Id}", consulta);
    }

    private static async Task<Ok<Consulta>> Ver(long id, Sesion s, ServicioConsultas c, CancellationToken ct) =>
        TypedResults.Ok(await c.Ver(s.Ctx, id, ct));

    private static async Task<Ok<Consulta>> Escribir(long id, NuevoMensajeConsulta m, Sesion s, ServicioConsultas c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(m);
        return TypedResults.Ok(await c.Escribir(s.Ctx, id, m.Texto, m.Enlace, ct));
    }

    private static async Task<Ok<Consulta>> Cerrar(long id, CierreConsulta cierre, Sesion s, ServicioConsultas c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cierre);
        return TypedResults.Ok(await c.Cerrar(s.Ctx, id, cierre.Nota, ct));
    }
}

/// <summary>#923: reglas de las consultas; los avisos por correo salen por la cola, en la misma transacción.</summary>
public sealed class ServicioConsultas(Pg pg, Configuracion config)
{
    private static readonly Rol[] Ciudadanos = [Rol.Ciudadano, Rol.Moral];

    public async Task<IReadOnlyList<ResumenConsulta>> Listar(Contexto ctx, bool soloAbiertas, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var filas = await tx.Consultas(soloAbiertas, ct);
        await tx.Confirmar(ct);
        return [.. filas.Select(Resumen)];
    }

    public async Task<Consulta> Ver(Contexto ctx, long id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var v = await Vista(tx, id, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    public async Task<Consulta> Abrir(Contexto ctx, string? folio, string? texto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirRol(Ciudadanos);
        var t = ReglasConsulta.Texto(texto);
        var f = string.IsNullOrWhiteSpace(folio) ? null : folio.Trim();
        await using var tx = await pg.Iniciar(ctx, ct);
        var (resultado, id) = await tx.AbrirConsulta(f, t, ct);
        switch (resultado)
        {
            case "ok":
                break;
            case "identidad":
                throw new Prohibido(Core.Predios.IdentidadPrimero.Motivo);
            case "tramite":
                throw new NoEncontrado("trámite");
            case "general":
                throw new Validacion("folio", "Elige el trámite sobre el que tienes la duda");
            case "revision":
                throw new Conflicto("Solo puedes escribirle a un Gestor sobre un trámite que ya enviaste y está en revisión. El pago del predial no cuenta");
            case "terminado":
                throw new Conflicto("Ese trámite ya terminó; para otra duda, llama al 921 000 0000, ext. 1200");
            case "abierta":
                throw new Conflicto("Ese trámite ya tiene una consulta abierta; sigue en ella");
            default:
                throw new Prohibido("solo el ciudadano abre consultas");
        }
        await AvisarAlGestor(tx, id!.Value, nueva: true, ct);
        var v = await Vista(tx, id.Value, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    public async Task<Consulta> Escribir(Contexto ctx, long id, string? texto, string? enlace, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        var t = ReglasConsulta.Texto(texto);
        var ciudadano = Ciudadanos.Contains(actor.Rol);
        if (ciudadano && !string.IsNullOrWhiteSpace(enlace))
        {
            throw new Validacion("enlace", "Solo el Gestor manda enlaces");
        }
        var e = ReglasConsulta.Enlace(enlace);
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.EscribirConsulta(id, t, e, ct))
        {
            case "ok":
                break;
            case "no_existe":
                throw new NoEncontrado("consulta");
            case "cerrada":
                throw new Conflicto("La consulta ya está cerrada; si tienes otra duda, abre otra");
            case "turno":
                throw new Conflicto("Espera la respuesta del Gestor antes de escribir otra vez");
            case "tope":
                throw new Conflicto($"Ya enviaste {ReglasConsulta.MensajesCiudadano} mensajes en esta consulta; el Gestor la cerrará o te dirá qué trámite seguir");
            default:
                throw new Prohibido("esta consulta la atiende otro Gestor");
        }
        if (ciudadano)
        {
            await AvisarAlGestor(tx, id, nueva: false, ct);
        }
        else if ((await tx.CorreosConsulta(id, ct)).Ciudadano is { } correo)
        {
            var fila = await tx.Consulta(id, ct);
            await tx.Encolar(Correos.ConsultaRespondida(Correo.Desde(correo), fila?.Folio, EnlaceCiudadano(id)), null, ct);
        }
        var v = await Vista(tx, id, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    public async Task<Consulta> Cerrar(Contexto ctx, long id, string? nota, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        var n = ReglasConsulta.Nota(nota);
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.CerrarConsulta(id, n, ct))
        {
            case "ok":
                break;
            case "no_existe":
                throw new NoEncontrado("consulta");
            case "cerrada":
                throw new Conflicto("La consulta ya estaba cerrada");
            default:
                throw new Prohibido("solo el Gestor que la atiende la cierra");
        }
        var v = await Vista(tx, id, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    private string EnlaceCiudadano(long id) => $"{config.UrlPublica}/mis-consultas/{id}";

    /// <summary>Al Gestor que la atiende, un correo sin el contenido (lo lee dentro del sistema). Si está libre, nadie.</summary>
    private async Task AvisarAlGestor(PgTx tx, long id, bool nueva, CancellationToken ct)
    {
        if ((await tx.CorreosConsulta(id, ct)).Gestor is { } correo)
        {
            var fila = await tx.Consulta(id, ct);
            await tx.Encolar(Correos.ConsultaParaGestor(Correo.Desde(correo), nueva, fila?.Folio, $"{config.UrlPublica}/personal/consultas/{id}"), null, ct);
        }
    }

    private static async Task<Consulta> Vista(PgTx tx, long id, Actor actor, CancellationToken ct)
    {
        var f = await tx.Consulta(id, ct) ?? throw new NoEncontrado("consulta");
        var personal = actor.Rol.EsPersonal();
        var mensajes = (await tx.MensajesConsulta(id, ct))
            .Select(m => new MensajeConsulta(
                m.Id, m.DelPersonal,
                personal ? m.Autor ?? (m.DelPersonal ? "Gestor" : "Solicitante") : m.DelPersonal ? "Gestor del Catastro" : "Tú",
                m.Texto, m.Enlace, PgTx.Utc(m.CreadoEn)))
            .ToList();
        var r = Resumen(f);
        return new Consulta(r.Id, r.Folio, r.Tipo, r.Estado, r.Solicitante, r.Gestor, r.Mia, r.CreadaEn, r.CerradaEn, r.NotaCierre,
            r.EsperaGestor, r.UltimoEn, r.DiasSinRespuesta, r.Atrasada, r.MensajesRestantes, mensajes);
    }

    private static ResumenConsulta Resumen(PgTx.FilaConsulta f) => new(
        f.Id, f.Folio, f.Tipo is null ? null : EnumBd.Parse<TipoTramite>(f.Tipo), f.Estado, f.Solicitante, f.Gestor, f.Mia,
        PgTx.Utc(f.CreadaEn), f.CerradaEn is { } c ? PgTx.Utc(c) : null, f.NotaCierre, f.EsperaGestor, PgTx.Utc(f.UltimoEn),
        f.DiasSinRespuesta, f.DiasSinRespuesta > ReglasConsulta.DiasRespuesta,
        f.Estado == "abierta" ? Math.Max(0, ReglasConsulta.MensajesCiudadano - f.DelCiudadano) : 0);
}
