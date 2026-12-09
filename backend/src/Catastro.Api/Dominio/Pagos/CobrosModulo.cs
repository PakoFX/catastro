using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Pagos;

/// <param name="Monto">Importe de una unidad.</param>
public sealed record TarifaCobro(long TarifaId, string Concepto, Dinero Monto);

/// <param name="Estado"><c>por_autorizar</c>, <c>pendiente</c>, <c>pagada</c>, <c>expirada</c> o <c>cancelada</c> (devuelta).</param>
/// <param name="Observaciones">Motivo del Director si la devolvió o rechazó.</param>
public sealed record PropuestaCobroDto(string Estado, Dinero Monto, IReadOnlyList<ConceptoPago> Conceptos, string? Observaciones);

/// <param name="Listo">El expediente está completo y no hay una propuesta viva: el Gestor ya puede proponer.</param>
public sealed record CobrosTramite(bool Listo, IReadOnlyList<TarifaCobro> Tarifas, PropuestaCobroDto? Propuesta);

public sealed record RenglonPropuesto(long TarifaId, int Cantidad);

public sealed record SolicitudCobros(IReadOnlyList<RenglonPropuesto> Renglones);

/// <param name="Decision"><c>autoriza</c>, <c>devuelve</c> o <c>rechaza</c>.</param>
/// <param name="Motivo">Obligatorio al devolver o rechazar (mínimo 5 caracteres).</param>
public sealed record SolicitudDecisionCobros(string Decision, string? Motivo);

/// <summary>RF-COB-01: el Gestor propone los cobros de un movimiento y el Director los autoriza, devuelve o rechaza.</summary>
public sealed class CobrosModulo : IModulo
{
    private const string Proponer = "cobro:proponer:todos";
    private const string Autorizar = "cobro:autorizar:todos";

    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioCobros>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/tramites/{folio}/cobros").WithTags("pagos");
        g.MapGet("", Consultar).WithName("cobros_tramite")
            .WithSummary("RF-COB-01: tarifas y propuesta de cobros de un movimiento.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("", ProponerCobros).WithName("proponer_cobros")
            .WithSummary("El Gestor propone los cobros con el expediente completo. Permiso `cobro:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/decision", Decidir).WithName("decidir_cobros")
            .WithSummary("El Director autoriza (queda por pagar), devuelve o rechaza los cobros. Permiso `cobro:autorizar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Ok<CobrosTramite>> Consultar(string folio, Sesion s, ServicioCobros cobros, CancellationToken ct)
    {
        s.Exigir(s.Tiene(Autorizar) ? Autorizar : Proponer);
        return TypedResults.Ok(await cobros.Consultar(s.Ctx, folio, ct));
    }

    private static async Task<Ok<CobrosTramite>> ProponerCobros(string folio, SolicitudCobros c, Sesion s, ServicioCobros cobros, CancellationToken ct)
    {
        s.Exigir(Proponer);
        return TypedResults.Ok(await cobros.Proponer(s.Ctx, folio, [.. (c.Renglones ?? []).Select(r => new RenglonCobro(r.TarifaId, r.Cantidad))], ct));
    }

    private static async Task<Ok<CobrosTramite>> Decidir(string folio, SolicitudDecisionCobros c, Sesion s, ServicioCobros cobros, CancellationToken ct)
    {
        s.ExigirReciente(Autorizar);
        var decision = EnumBd.TryParse<DecisionCobro>(c.Decision ?? "", out var d) ? d : throw new Validacion("decision", "Elige autoriza, devuelve o rechaza");
        return TypedResults.Ok(await cobros.Decidir(s.Ctx, folio, decision, c.Motivo, ct));
    }
}

public sealed class ServicioCobros(Pg pg, IReloj reloj)
{
    private static async Task<Tramite> Movimiento(PgTx tx, string folio, CancellationToken ct)
    {
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        return Cobro.SeProponen(t.Tipo) ? t : throw new NoEncontrado("trámite");
    }

    private static async Task<bool> Listo(PgTx tx, Tramite t, PropuestaCobro? p, CancellationToken ct)
    {
        if (t.Estado != EstadoTramite.EnRevision || p?.Orden.Estado == EstadoOrdenPago.PorAutorizar)
        {
            return false;
        }
        var (requisitos, vigentes) = await tx.Expediente(t.Folio, ct);
        return Documentos.Situacion(requisitos, vigentes).Dictamen == true;
    }

    private static async Task<CobrosTramite> Vista(PgTx tx, Tramite t, CancellationToken ct)
    {
        var p = await tx.PropuestaCobro(t.Id, ct);
        var tarifas = await tx.ConceptosVigentes(t.Tipo, ct);
        return new CobrosTramite(
            await Listo(tx, t, p, ct),
            [.. tarifas.Select(x => new TarifaCobro(x.TarifaId, x.Descripcion, x.Monto))],
            p is null ? null : new PropuestaCobroDto(p.Orden.Estado.Texto(), p.Orden.Monto, [.. p.Conceptos.Select(c => new ConceptoPago(c.Descripcion, c.Monto))], p.Observaciones));
    }

    public async Task<CobrosTramite> Consultar(Contexto ctx, string folio, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var v = await Vista(tx, await Movimiento(tx, folio, ct), ct);
        await tx.Confirmar(ct);
        return v;
    }

    public async Task<CobrosTramite> Proponer(Contexto ctx, string folio, IReadOnlyList<RenglonCobro> renglones, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Movimiento(tx, folio, ct);
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie propone los cobros de su propio trámite");
        }
        await ServicioCasos.Llevar(tx, t, actor, ct);
        if (!await Listo(tx, t, await tx.PropuestaCobro(t.Id, ct), ct))
        {
            throw new Conflicto("Falta completar el expediente o ya hay una propuesta en espera del Director");
        }
        var conceptos = Cobro.Renglones(await tx.ConceptosVigentes(t.Tipo, ct), renglones);
        await tx.ProponerOrden(t.Id, conceptos, Cobro.MontoOrden(conceptos), actor.UsuarioId, reloj.Ahora().AddHours(ServicioPagos.VigenciaOrdenHoras), ct);
        var v = await Vista(tx, t, ct);
        await tx.Confirmar(ct);
        return v;
    }

    public async Task<CobrosTramite> Decidir(Contexto ctx, string folio, DecisionCobro decision, string? motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        var m = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
        if (decision != DecisionCobro.Autoriza && (m?.Length ?? 0) < 5)
        {
            throw new Validacion("motivo", "Explica el motivo en al menos 5 caracteres");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Movimiento(tx, folio, ct);
        if (await tx.PropuestaCobro(t.Id, ct) is not { Orden.Estado: EstadoOrdenPago.PorAutorizar } p)
        {
            throw new Conflicto("No hay cobros por autorizar");
        }
        if (p.Autor == actor.UsuarioId || t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("no puedes decidir lo que tú propusiste o pediste");
        }
        // RF-MOV-08: la diferencia por superficie se decide con el trámite ya pagado y su orden de trabajo abierta.
        var diferencia = t.Estado == EstadoTramite.PorAutorizar;
        if (diferencia && decision == DecisionCobro.Rechaza)
        {
            throw new Conflicto("Devuelve la diferencia o rechaza el plano desde su orden de trabajo");
        }
        p.Orden.Aplicar(decision == DecisionCobro.Autoriza ? new EventoOrden.Autorizar() : new EventoOrden.Cancelar(m!), actor);
        await tx.DecidirOrden(p.Orden, actor.UsuarioId, reloj.Ahora().AddHours(ServicioPagos.VigenciaOrdenHoras), m, ct);
        if (diferencia && decision == DecisionCobro.Autoriza)
        {
            await tx.Encolar(new AvisarTramite(t.Id, EstadoTramite.PorPagar), null, ct);
        }
        if (!diferencia && decision != DecisionCobro.Devuelve)
        {
            var cambio = t.Transicionar(decision == DecisionCobro.Autoriza ? EventoTramite.AutorizarCobros : EventoTramite.Denegar, actor, m);
            if (!await tx.GuardarEstadoTramite(t, cambio, ct))
            {
                throw new Conflicto("el trámite cambió mientras tanto");
            }
            if (decision == DecisionCobro.Rechaza && t.Tipo == TipoTramite.Alta)
            {
                await tx.CerrarBorradores(t.Id, ct);
            }
        }
        var v = await Vista(tx, t, ct);
        await tx.Confirmar(ct);
        return v;
    }
}
