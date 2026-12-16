using System.Text.Json.Serialization;
using Catastro.Api.Dominio.Pagos;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Predios;

/// <param name="Periodo">Bimestre, de 1 a 6.</param>
public sealed record BimestreAdeudado(long Id, short Ejercicio, short Periodo, Dinero Saldo)
{
    internal DesglosePredial? Desglose { get; init; }
}

/// <param name="Bimestres">Los que faltan por pagar desde la adquisición y dentro de los últimos 30 bimestres (lo más viejo prescribe), del más viejo al más nuevo.</param>
/// <param name="FolioEnCurso">Pago que ya empezaste; se termina desde ahí.</param>
/// <param name="OrdenVencida">Indica si la orden del pago en curso ya venció y se puede abrir otra.</param>
/// <param name="PuedeCambiarBimestres">Indica si la orden está viva sin cargos abiertos y el solicitante puede cambiar los bimestres.</param>
public sealed record AdeudoPredial(
    IReadOnlyList<BimestreAdeudado> Bimestres,
    Dinero Total,
    string? FolioEnCurso,
    bool OrdenVencida = false,
    bool PuedeCambiarBimestres = false);

/// <param name="Cuantos">Cuántos bimestres se pagan, empezando por el más viejo.</param>
public sealed record SolicitudPagoPredial([property: JsonNumberHandling(JsonNumberHandling.Strict)] int Cuantos);

/// <summary>RF-PAG-09: el predial se paga en línea por bimestres, del más viejo al más nuevo. El personal solo consulta.</summary>
public sealed class PredialModulo : IModulo
{
    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioPredial>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/predios/{uuid:guid}/predial").WithTags("recibos");
        g.MapGet("", Consultar).WithName("adeudo_predial")
            .WithSummary("Bimestres del predial por pagar desde la adquisición.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/pago", Pagar).WithName("pagar_predial")
            .WithSummary("Abre el pago de los bimestres más viejos; se paga como cualquier trámite. Si ya hay uno vivo, regresa ese.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Ok<AdeudoPredial>> Consultar(Guid uuid, Sesion s, ServicioPredial predial, CancellationToken ct)
    {
        s.Exigir(s.Tiene("predio:ver:todos") ? "predio:ver:todos" : "predio:ver:propios");
        return TypedResults.Ok(await predial.Consultar(s.Ctx, uuid, ct));
    }

    private static async Task<Ok<DetalleTramiteDto>> Pagar(Guid uuid, SolicitudPagoPredial c, Sesion s, ServicioPredial predial, CancellationToken ct)
    {
        s.Exigir("pago:pagar:propios");
        return TypedResults.Ok(DetalleTramiteDto.De(await predial.Abrir(s.Ctx, uuid, c.Cuantos, ct)));
    }
}

public sealed class ServicioPredial(Pg pg, IReloj reloj)
{
    public async Task<AdeudoPredial> Consultar(Contexto ctx, Guid uuid, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var p = await tx.PredioParaTramite(uuid, ct) ?? throw new NoEncontrado("predio");
        if (await tx.PredioExento(p.PredioId, ct))
        {
            await tx.Confirmar(ct);
            return new AdeudoPredial([], Dinero.Cero, null);
        }
        var b = await tx.BimestresAdeudados(p.PredioId, ct);
        var folio = await tx.TramiteAbierto(p.PredioId, TipoTramite.Predial, ct);
        var ordenVencida = false;
        var puedeCambiarBimestres = false;
        if (folio is not null && await tx.TramiteParaActualizar(folio, ct) is { } abierto)
        {
            var orden = await tx.OrdenDelTramite(abierto.Id, ct);
            var ahora = reloj.Ahora();
            var cargos = orden is null ? [] : await tx.Cargos(orden.Id, ct);
            var esDelActor = ctx.Actor is { } actor && abierto.SolicitanteId == actor.UsuarioId;
            var vivo = orden is { Estado: EstadoOrdenPago.Pendiente } o && o.FechaLimite > ahora;
            var tieneCargosAbiertos = cargos.Any(c => c.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending);
            var intentoAbierto = await tx.IntentoAbierto(abierto.Id, ct) is not null;
            var tarjetaEnCurso = cargos.Any(c =>
                c.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending && c.CreadoEn > ahora.AddMinutes(-ServicioPagos.MinutosTarjetaEnCurso));
            ordenVencida = esDelActor && !intentoAbierto && !tarjetaEnCurso && (
                orden is null
                || orden.Estado == EstadoOrdenPago.Expirada
                || (orden.Estado == EstadoOrdenPago.Pendiente && orden.FechaLimite <= ahora));
            puedeCambiarBimestres = esDelActor && vivo && !intentoAbierto && !tieneCargosAbiertos && b.Count > 0;
        }
        await tx.Confirmar(ct);
        return new AdeudoPredial(b, Dinero.Sumar(b.Select(x => x.Saldo)), folio, ordenVencida, puedeCambiarBimestres);
    }

    public async Task<DetalleTramite> Abrir(Contexto ctx, Guid uuid, int cuantos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        await tx.ExigirIdentidad(actor, ct); // RF-CTA-16
        var p = await tx.PredioParaTramite(uuid, ct) ?? throw new NoEncontrado("predio");
        // Uno a la vez por predio: dos personas no abren la misma deuda.
        await tx.BloquearPredial(p.PredioId, ct);
        if (await tx.PredioExento(p.PredioId, ct))
        {
            throw new Conflicto("Este predio está exento del pago predial");
        }
        if (await tx.PredialDeOtro(p.PredioId, ct))
        {
            throw new Conflicto("Otra persona ya está pagando el predial de este predio");
        }
        var bimestres = await tx.BimestresAdeudados(p.PredioId, ct);
        if (bimestres.Count == 0)
        {
            throw new Conflicto("No hay predial por pagar");
        }
        if (cuantos < 1 || cuantos > bimestres.Count)
        {
            // Con un solo bimestre pendiente, «Elige de 1 a 1 bimestres» no se entiende.
            throw new Validacion("cuantos", bimestres.Count == 1 ? "Solo debes 1 bimestre: paga ese" : $"Elige de 1 a {bimestres.Count} bimestres");
        }
        var elegidos = bimestres.Take(cuantos).ToList();
        var folioAbierto = await tx.TramiteAbierto(p.PredioId, TipoTramite.Predial, ct);
        if (await tx.PredialConIntento(p.PredioId, [.. elegidos.Select(b => b.Id)], folioAbierto, ct))
        {
            throw new Conflicto(ServicioPagos.PredialPendiente);
        }
        if (folioAbierto is not null)
        {
            var abierto = await tx.TramiteParaActualizar(folioAbierto, ct) ?? throw new NoEncontrado("trámite");
            var orden = await tx.OrdenDelTramite(abierto.Id, ct);
            var ahora = reloj.Ahora();
            var cargos = orden is null ? [] : await tx.Cargos(orden.Id, ct);
            var vivo = orden is { Estado: EstadoOrdenPago.Pendiente } o && o.FechaLimite > ahora;
            var tieneCargosAbiertos = cargos.Any(c => c.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending);
            var intentoAbierto = await tx.IntentoAbierto(abierto.Id, ct) is not null;
            // Una orden vencida ya no acepta SPEI ni tienda; solo se espera a una tarjeta recién enviada.
            var tarjetaEnCurso = cargos.Any(c =>
                c.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending && c.CreadoEn > ahora.AddMinutes(-ServicioPagos.MinutosTarjetaEnCurso));

            if (abierto.SolicitanteId != actor.UsuarioId || intentoAbierto || orden is { Estado: EstadoOrdenPago.Pagada or EstadoOrdenPago.PorAutorizar })
            {
                var d0 = await tx.DetalleTramite(folioAbierto, ct) ?? throw new NoEncontrado("trámite");
                await tx.Confirmar(ct);
                return d0;
            }
            if (vivo)
            {
                var conceptosActuales = await tx.ConceptosDeOrden(orden!.Id, ct);
                if (MismosConceptos(conceptosActuales, elegidos))
                {
                    var d0 = await tx.DetalleTramite(folioAbierto, ct) ?? throw new NoEncontrado("trámite");
                    await tx.Confirmar(ct);
                    return d0;
                }
                if (tieneCargosAbiertos)
                {
                    throw new Conflicto("Ya hay un intento de pago en curso; termínalo o espera a que venza");
                }
            }
            else if (tarjetaEnCurso)
            {
                var d0 = await tx.DetalleTramite(folioAbierto, ct) ?? throw new NoEncontrado("trámite");
                await tx.Confirmar(ct);
                return d0;
            }

            if (orden is { Estado: EstadoOrdenPago.Pendiente })
            {
                orden.Aplicar(new EventoOrden.Expirar(), null);
                await tx.GuardarOrden(orden, ct);
            }
            // La orden venció sin pago o el solicitante cambió los bimestres sin cargos abiertos: se cierra y se abre otra.
            if (!await tx.GuardarEstadoTramite(abierto, abierto.Transicionar(EventoTramite.ExpirarOrden, null, null), ct))
            {
                throw new Conflicto("El pago cambió mientras tanto; vuelve a intentarlo");
            }
        }
        var hoy = reloj.Hoy();
        var (id, folio) = await tx.CrearTramite(
            new NuevoTramite(TipoTramite.Predial, actor.UsuarioId, p.TitularId, [p.PredioId], hoy.AddDays(ServicioPagos.VigenciaOrdenHoras / 24)), ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (!await tx.GuardarEstadoTramite(t, t.Transicionar(EventoTramite.AbrirPago, null, null), ct))
        {
            throw new Conflicto("El pago cambió mientras tanto; vuelve a intentarlo");
        }
        await tx.CrearOrdenPredial(id, elegidos, reloj.Ahora().AddHours(ServicioPagos.VigenciaOrdenHoras), ct);
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    private static bool MismosConceptos(IReadOnlyList<Concepto> actuales, List<BimestreAdeudado> elegidos) =>
        actuales.Count == elegidos.Count
        && actuales.Zip(elegidos).All(p => p.First.HistorialId == p.Second.Id && p.First.Monto == p.Second.Saldo);
}

/// <summary>
/// Trabajo <c>refrescar_adeudos</c>: la ficha del predio muestra el saldo desde una vista materializada. Corre después de
/// cada pago y al empezar cada bimestre; cada corrida agenda la del siguiente (0049).
/// </summary>
public sealed class ManejadorRefrescarAdeudos(PgSistema sistema) : Catastro.Api.Trabajos.IManejadorTrabajo
{
    public string Tipo => "refrescar_adeudos";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        await using var tx = await sistema.Iniciar(Contexto.Sistema(), ct);
        await tx.RefrescarAdeudos(ct);
        await tx.Confirmar(ct);
    }
}
