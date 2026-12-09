using Catastro.Api.Dominio.Pagos;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Pagos;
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
public sealed record AdeudoPredial(IReadOnlyList<BimestreAdeudado> Bimestres, Dinero Total, string? FolioEnCurso);

/// <param name="Cuantos">Cuántos bimestres se pagan, empezando por el más viejo.</param>
public sealed record SolicitudPagoPredial(int Cuantos);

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
        await tx.Confirmar(ct);
        return new AdeudoPredial(b, Dinero.Sumar(b.Select(x => x.Saldo)), folio);
    }

    public async Task<DetalleTramite> Abrir(Contexto ctx, Guid uuid, int cuantos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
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
        if (await tx.TramiteAbierto(p.PredioId, TipoTramite.Predial, ct) is { } folioAbierto)
        {
            var abierto = await tx.TramiteParaActualizar(folioAbierto, ct) ?? throw new NoEncontrado("trámite");
            var orden = await tx.OrdenDelTramite(abierto.Id, ct);
            var vivo = orden is { Estado: EstadoOrdenPago.Pendiente } o && o.FechaLimite > reloj.Ahora();
            // Una orden vencida ya no acepta SPEI ni tienda; solo se espera a una tarjeta recién enviada.
            var enCurso = orden is not null && (await tx.Cargos(orden.Id, ct)).Any(c =>
                c.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending && c.CreadoEn > reloj.Ahora().AddMinutes(-ServicioPagos.MinutosTarjetaEnCurso));
            if (vivo || enCurso || abierto.SolicitanteId != actor.UsuarioId)
            {
                var d0 = await tx.DetalleTramite(folioAbierto, ct) ?? throw new NoEncontrado("trámite");
                await tx.Confirmar(ct);
                return d0;
            }
            // La orden venció sin pago: se cierra y se abre otra con la deuda de hoy.
            if (!await tx.GuardarEstadoTramite(abierto, abierto.Transicionar(EventoTramite.ExpirarOrden, null, null), ct))
            {
                throw new Conflicto("El pago cambió mientras tanto; vuelve a intentarlo");
            }
        }
        var bimestres = await tx.BimestresAdeudados(p.PredioId, ct);
        if (bimestres.Count == 0)
        {
            throw new Conflicto("No hay predial por pagar");
        }
        if (cuantos < 1 || cuantos > bimestres.Count)
        {
            throw new Validacion("cuantos", $"Elige de 1 a {bimestres.Count} bimestres");
        }
        var hoy = reloj.Hoy();
        var (id, folio) = await tx.CrearTramite(
            new NuevoTramite(TipoTramite.Predial, actor.UsuarioId, p.TitularId, [p.PredioId], hoy.AddDays(ServicioPagos.VigenciaOrdenHoras / 24)), ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (!await tx.GuardarEstadoTramite(t, t.Transicionar(EventoTramite.AbrirPago, null, null), ct))
        {
            throw new Conflicto("El pago cambió mientras tanto; vuelve a intentarlo");
        }
        await tx.CrearOrdenPredial(id, [.. bimestres.Take(cuantos)], reloj.Ahora().AddHours(ServicioPagos.VigenciaOrdenHoras), ct);
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }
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
