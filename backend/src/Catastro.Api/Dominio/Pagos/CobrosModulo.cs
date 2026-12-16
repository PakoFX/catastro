using System.Globalization;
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

/// <param name="Monto">Importe de una unidad; en lo que se propone con importe (#1119), el precio de referencia.</param>
/// <param name="PorUnidad">Se cobra por bloque de superficie: se propone con cantidad. Si no, con importe en pesos (#1119).</param>
public sealed record TarifaCobro(long TarifaId, string Concepto, Dinero Monto, bool PorUnidad);

/// <param name="Estado"><c>por_autorizar</c>, <c>pendiente</c>, <c>pagada</c>, <c>expirada</c> o <c>cancelada</c> (devuelta).</param>
/// <param name="Observaciones">Motivo del Director si la devolvió o rechazó.</param>
public sealed record PropuestaCobroDto(string Estado, Dinero Monto, IReadOnlyList<ConceptoPago> Conceptos, string? Observaciones);

/// <param name="Listo">El expediente está completo y no hay una propuesta viva: el Gestor ya puede proponer.</param>
/// <param name="OtId">Orden de trabajo del trámite, para ver el trazo antes de decidir (#490).</param>
/// <param name="Avisos">Lo que no cuadra en la propuesta por autorizar. Solo sugiere: no impide decidir (#490).</param>
public sealed record CobrosTramite(bool Listo, IReadOnlyList<TarifaCobro> Tarifas, PropuestaCobroDto? Propuesta, SugerenciaCobro? Sugerencia, long? OtId, IReadOnlyList<AvisoCobro> Avisos);

public sealed record SugerenciaCobro(string? SuperficieDeclaradaM2, IReadOnlyList<RenglonSugerido> Renglones, Dinero Total);
public sealed record RenglonSugerido(long TarifaId, int Cantidad, Dinero Importe);

/// <param name="Cantidad">Cuántos bloques, en lo que se cobra por unidad.</param>
/// <param name="Importe">#1119: cuánto se cobra, en pesos con hasta dos decimales, en lo demás.</param>
public sealed record RenglonPropuesto(long TarifaId, int? Cantidad = null, string? Importe = null);

public sealed record SolicitudCobros(IReadOnlyList<RenglonPropuesto> Renglones);

/// <param name="Decision"><c>autoriza</c>, <c>devuelve</c> o <c>rechaza</c>.</param>
/// <param name="Motivo">Obligatorio al devolver o rechazar (mínimo 5 caracteres).</param>
public sealed record SolicitudDecisionCobros(string Decision, string? Motivo);

/// <summary>RF-COB-01: el Gestor propone los cobros de un movimiento y el Director los autoriza, devuelve o rechaza.</summary>
public sealed class CobrosModulo : IModulo
{
    private const string Proponer = "cobro:proponer:todos";
    private const string Autorizar = "cobro:autorizar:todos";
    private static readonly string[] VerCobros = [Proponer, Autorizar, "tramite:ver:todos"];

    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioCobros>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/tramites/{folio}/cobros").WithTags("pagos");
        g.MapGet("", Consultar).WithName("cobros_tramite")
            .WithSummary("RF-COB-01: tarifas y propuesta de cobros de un movimiento.")
            .WithDescription("Consulta de solo lectura. Permisos: `tramite:ver:todos`, `cobro:proponer:todos` o `cobro:autorizar:todos`.")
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
        s.Exigir(VerCobros.FirstOrDefault(s.Tiene) ?? Proponer);
        return TypedResults.Ok(await cobros.Consultar(s.Ctx, folio, ct));
    }

    private static async Task<Ok<CobrosTramite>> ProponerCobros(string folio, SolicitudCobros c, Sesion s, ServicioCobros cobros, CancellationToken ct)
    {
        s.Exigir(Proponer);
        if (c.Renglones is null || c.Renglones.Any(r => r is null))
        {
            throw new Validacion("renglones", "Los renglones deben contener conceptos válidos");
        }
        return TypedResults.Ok(await cobros.Proponer(s.Ctx, folio, [.. c.Renglones.Select(Renglon)], ct));
    }

    private static RenglonCobro Renglon(RenglonPropuesto r)
    {
        if (r.Importe is null)
        {
            return new(r.TarifaId, r.Cantidad ?? 0);
        }
        if (r.Cantidad is not (null or 1))
        {
            throw new Validacion("renglones", "Escribe el importe o la cantidad, no los dos");
        }
        try
        {
            return new(r.TarifaId, 1, Dinero.Parse(r.Importe.Trim()));
        }
        catch (ErrorDinero)
        {
            throw new Validacion("renglones", "Escribe el importe en pesos, con hasta dos decimales");
        }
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
    private static Tramite Movimiento(Tramite? t) =>
        t is not null && Cobro.SeProponen(t.Tipo) ? t : throw new NoEncontrado("trámite");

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
        var p = await tx.PropuestaCobro(t.Id, bloquear: false, ct);
        var tarifas = await tx.ConceptosVigentes(t.Tipo, ct);
        var listo = await Listo(tx, t, p, ct);
        // #1139: sin superficie declarada se sugiere solo el plano base; si al medir sale más, se cobra la diferencia (RF-MOV-08).
        var sugerencia = listo && t.Tipo == TipoTramite.Alta && !await tx.TramiteExento(t.Id, ct)
            ? Sugerir(await tx.SuperficieDeclaradaAlta(t.Id, ct), tarifas)
            : null;
        var trazo = t.Tipo == TipoTramite.Alta ? await tx.TrazoDelCobro(t.Id, ct) : null;
        return new CobrosTramite(
            listo,
            [.. tarifas.Select(x => new TarifaCobro(x.TarifaId, x.Descripcion, x.Monto, Cobro.PorUnidad(x)))],
            p is null ? null : new PropuestaCobroDto(p.Orden.Estado.Texto(), p.Orden.Monto, [.. p.Conceptos.Select(c => new ConceptoPago(c.Descripcion, c.Monto))], p.Observaciones),
            sugerencia,
            trazo?.OtId,
            p?.Orden.Estado == EstadoOrdenPago.PorAutorizar && trazo is { } z ? await Avisos(tx, t, z.AreaM2, z.BloquesPropuestos, ct) : []);
    }

    // #490: el detector solo sugiere. Compara la propuesta con la escritura y con el trazo actual del Gestor.
    private static async Task<IReadOnlyList<AvisoCobro>> Avisos(PgTx tx, Tramite t, decimal? areaM2, int? propuestos, CancellationToken ct)
    {
        var declarada = await tx.SuperficieDeclaradaAlta(t.Id, ct);
        var segunTrazo = areaM2 is > 0 and { } area ? (await tx.DiferenciaPorSuperficie(t.Id, area, soloPagado: true, ct))?.Cantidad ?? 0 : (int?)null;
        return RevisionCobro.Avisos(declarada, areaM2, propuestos, segunTrazo);
    }

    private static (Concepto Plano, decimal BaseM2, Concepto Adicional, decimal BloqueM2)? TarifasSuperficie(IReadOnlyList<Concepto> tarifas)
    {
        return tarifas.Where(t => t.BaseM2 is not null).ToArray() is [{ BaseM2: { } baseM2 } plano]
            && tarifas.Where(t => t.BloqueM2 is not null).ToArray() is [{ BloqueM2: { } bloqueM2 } adicional]
            && plano.TarifaId != adicional.TarifaId
            ? (plano, baseM2, adicional, bloqueM2)
            : null;
    }

    // El alta parte de la escritura. La tolerancia del trazo validado pertenece al ajuste posterior.
    private static decimal BloquesDeclarados(decimal superficie, decimal baseM2, decimal bloqueM2) =>
        decimal.Ceiling(Math.Max(superficie - baseM2, 0m) / bloqueM2);

    private static SugerenciaCobro? Sugerir(decimal? superficie, IReadOnlyList<Concepto> tarifas)
    {
        if (TarifasSuperficie(tarifas) is not ({ Unidad: "MXN" } plano, var baseM2, { Unidad: "MXN" } adicional, var bloqueM2))
        {
            return null;
        }
        var bloques = BloquesDeclarados(superficie ?? 0m, baseM2, bloqueM2);
        if (bloques > Cobro.CantidadMaximaRenglon)
        {
            return null;
        }
        var importeAdicional = adicional.Monto.Multiplicar(bloques);
        var total = plano.Monto + importeAdicional;
        return total == Dinero.Cero ? null : new SugerenciaCobro(
            superficie?.ToString(CultureInfo.InvariantCulture),
            bloques == 0m
                ? [new(plano.TarifaId, 1, plano.Monto)]
                : [new(plano.TarifaId, 1, plano.Monto), new(adicional.TarifaId, (int)bloques, importeAdicional)],
            total);
    }

    private static async Task ValidarCantidadesAlta(PgTx tx, Tramite t, IReadOnlyList<Concepto> tarifas, IReadOnlyList<RenglonCobro> renglones, CancellationToken ct)
    {
        var pedidos = renglones.Join(tarifas, r => r.TarifaId, tarifa => tarifa.TarifaId, (r, tarifa) => (r.Cantidad, Tarifa: tarifa)).ToArray();
        var planosBase = pedidos.Where(p => p.Tarifa.BaseM2 is not null).Sum(p => (long)p.Cantidad);
        if (planosBase > 1)
        {
            throw new Validacion("renglones", "El alta admite como máximo un plano catastral base");
        }
        if (planosBase == 0 && !await tx.TramiteExento(t.Id, ct))
        {
            throw new Validacion("renglones", "La propuesta del alta debe incluir un plano catastral base");
        }

        var adicionales = pedidos.Where(p => p.Tarifa.BloqueM2 is not null).ToArray();
        if (adicionales.Length == 0)
        {
            return;
        }
        if (await tx.SuperficieDeclaradaAlta(t.Id, ct) is null && !await tx.TramiteExento(t.Id, ct))
        {
            throw new Validacion("renglones", "No se declaró la superficie: propón solo el plano base. Si al medir el terreno sale más, el sistema propone el cobro de la diferencia");
        }
        if (TarifasSuperficie(tarifas) is not (_, var baseM2, _, var bloqueM2)
            || await tx.SuperficieDeclaradaAlta(t.Id, ct) is not (> 0 and { } superficie))
        {
            throw new Validacion("renglones", "No se pueden validar los bloques adicionales sin superficie declarada y tarifas de superficie inequívocas");
        }
        var maximo = BloquesDeclarados(superficie, baseM2, bloqueM2);
        if (adicionales[0].Cantidad > maximo)
        {
            throw new Validacion("renglones", maximo == 0
                ? "La superficie declarada está cubierta por el plano base y no admite bloques adicionales"
                : $"La superficie declarada admite como máximo {maximo.ToString(CultureInfo.InvariantCulture)} bloques adicionales");
        }
    }

    public async Task<CobrosTramite> Consultar(Contexto ctx, string folio, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var v = await Vista(tx, Movimiento(await tx.TramiteParaConsultar(folio, ct)), ct);
        await tx.Confirmar(ct);
        return v;
    }

    public async Task<CobrosTramite> Proponer(Contexto ctx, string folio, IReadOnlyList<RenglonCobro> renglones, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = Movimiento(await tx.TramiteParaActualizar(folio, ct));
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie propone los cobros de su propio trámite");
        }
        await ServicioCasos.Llevar(tx, t, actor, ct);
        if (!await Listo(tx, t, await tx.PropuestaCobro(t.Id, ct), ct))
        {
            throw new Conflicto("Falta completar el expediente o ya hay una propuesta en espera del Director");
        }
        var tarifas = await tx.ConceptosVigentes(t.Tipo, ct);
        var conceptos = Cobro.Renglones(tarifas, renglones);
        if (t.Tipo == TipoTramite.Alta)
        {
            await ValidarCantidadesAlta(tx, t, tarifas, renglones, ct);
        }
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
        var t = Movimiento(await tx.TramiteParaActualizar(folio, ct));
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
        // #490: la diferencia se paga en 15 días hábiles (hasta el fin del último); si no, el alta vence sin devolución.
        var limite = diferencia && decision == DecisionCobro.Autoriza
            ? PlazosExpediente.InicioDelDia((await tx.Vencimiento(reloj.Hoy(), PlazosExpediente.PlazoDiferencia, ct)).AddDays(1))
            : reloj.Ahora().AddHours(ServicioPagos.VigenciaOrdenHoras);
        await tx.DecidirOrden(p.Orden, actor.UsuarioId, limite, m, ct);
        if (decision == DecisionCobro.Devuelve)
        {
            await tx.RegistrarDevolucion(folio, m!, ct); // MIG-9 (#308): queda en el historial del caso
        }
        if (diferencia && decision == DecisionCobro.Autoriza)
        {
            await tx.Encolar(new AvisarTramite(t.Id, EstadoTramite.PorPagar), null, ct);
            await tx.Encolar(new VencerDiferencia(t.Id), limite, ct);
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
