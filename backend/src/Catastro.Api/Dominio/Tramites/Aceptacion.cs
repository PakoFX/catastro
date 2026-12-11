using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Tramites;

/// <param name="Codigo">Los 6 dígitos que llegaron al correo.</param>
public sealed record CodigoAceptacion(string Codigo);

/// <summary>RF-TRA-12: el solicitante acepta su constancia con el código de su correo (3 envíos, 5 intentos).</summary>
public sealed class AceptacionModulo : IModulo
{
    private static readonly string[] Solicitar = ["tramite:solicitar:propios", "tramite:solicitar:instrumento", "tramite:solicitar:a_nombre"];

    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioAceptacion>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/tramites/{folio}/aceptacion").WithTags("tramites");
        g.MapPost("/codigo", Enviar).WithName("enviar_codigo_aceptacion")
            .WithSummary("Manda al correo el código para aceptar la constancia.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("", Aceptar).WithName("aceptar_constancia")
            .WithSummary("Acepta la constancia con el código; después el solicitante la manda a revisión.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Accepted> Enviar(string folio, Sesion s, ServicioAceptacion a, CancellationToken ct)
    {
        s.Exigir(Solicitar.FirstOrDefault(s.Tiene) ?? Solicitar[0]);
        await a.Enviar(s.Ctx, folio, ct);
        return TypedResults.Accepted((string?)null);
    }

    private static async Task<Ok<DetalleTramiteDto>> Aceptar(string folio, CodigoAceptacion c, Sesion s, ServicioAceptacion a, CancellationToken ct)
    {
        s.Exigir(Solicitar.FirstOrDefault(s.Tiene) ?? Solicitar[0]);
        return TypedResults.Ok(DetalleTramiteDto.De(await a.Aceptar(s.Ctx, folio, c.Codigo, ct)));
    }
}

public sealed class ServicioAceptacion(Pg pg, IReloj reloj, IAleatorio azar)
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(30);

    /// <summary>#676: entre un envío y otro pasa al menos un minuto, como en el registro; un doble clic no gasta dos envíos.</summary>
    public static readonly TimeSpan EsperaEntreEnvios = TimeSpan.FromSeconds(60);

    private static async Task<Tramite> Propio(PgTx tx, Actor actor, string folio, CancellationToken ct)
    {
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        return t.SolicitanteId != actor.UsuarioId ? throw new Prohibido("solo quien solicitó el trámite lo acepta")
            : t.Tipo != TipoTramite.NoAdeudo || t.Estado != EstadoTramite.Recibido ? throw new Conflicto("Este trámite no espera aceptación")
            : t;
    }

    private static byte[] Huella(string folio, string codigo) => Hash.Sha256($"{folio}:{codigo}");

    public async Task Enviar(Contexto ctx, string folio, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        var codigo = azar.Codigo6();
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Propio(tx, actor, folio, ct);
        var correo = await tx.CorreoSolicitante(t.Id, ct) ?? throw new Conflicto("Verifica tu correo primero");
        var ahora = reloj.Ahora();
        // #676: el trámite está bloqueado (FOR UPDATE), así que dos envíos seguidos se forman y el segundo ve el primero.
        if (await tx.CodigoAceptacionVigenteDesde(t.Id, ahora - EsperaEntreEnvios, Vigencia, ct))
        {
            throw new Conflicto("Ya te mandamos un código hace menos de un minuto. Revisa tu correo, también la carpeta de no deseados.");
        }
        if (!await tx.FijarCodigoAceptacion(t.Id, Huella(folio, codigo), ahora + Vigencia, ct))
        {
            throw new Conflicto("Ya aceptaste o agotaste los envíos; cancela el trámite y pide otro");
        }
        await tx.Encolar(Correos.Aceptacion(correo, folio, codigo), null, ct);
        await tx.Confirmar(ct);
    }

    public async Task<DetalleTramite> Aceptar(Contexto ctx, string folio, string codigo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Propio(tx, actor, folio, ct);
        if (!await tx.UsarCodigoAceptacion(t.Id, Huella(folio, (codigo ?? "").Trim()), reloj.Ahora(), ct))
        {
            await tx.Confirmar(ct); // el intento cuenta aunque se responda error
            throw new Validacion("codigo", "El código no es correcto o ya venció");
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }
}
