using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Trabajos;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Trabajos;

/// <summary>Un trabajo de la cola. Nunca el payload (trae datos personales).</summary>
/// <param name="Estado">Estado derivado. <c>fallido</c> = agotó sus intentos (dead letter).</param>
/// <param name="EjecutarEn">Próximo intento (o cuándo se encoló, si ya terminó).</param>
/// <param name="UltimoError">Error del último intento. Se conserva tras reintentar, hasta el siguiente intento.</param>
public sealed record TrabajoCola(
    long Id, string Tipo, EstadoTrabajo Estado, short Intentos, short MaxIntentos, DateTimeOffset EjecutarEn,
    DateTimeOffset? TerminadoEn, string? UltimoError, DateTimeOffset? DescartadoEn, string? MotivoDescarte);

public sealed record PaginaTrabajos(IReadOnlyList<TrabajoCola> Elementos, long Total);

/// <summary>Conteo por estado para los mosaicos del tablero.</summary>
public sealed record ResumenCola(long Pendiente, long EnCurso, long Fallido, long Terminado, long Descartado);

/// <param name="Motivo">Obligatorio: queda en la cola y en la bitácora.</param>
public sealed record SolicitudDescarte(string? Motivo);

public sealed record ConsultaTrabajos(
    [property: FromQuery(Name = "estado")] string? Estado,
    [property: FromQuery(Name = "tipo")] string? Tipo,
    [property: FromQuery(Name = "pagina")] int? Pagina,
    [property: FromQuery(Name = "por_pagina")] int? PorPagina);

/// <summary>Administración de la cola de trabajos en segundo plano. Portado de dominio/trabajos.</summary>
public sealed class TrabajosModulo : IModulo
{
    private const string Permiso = "trabajo:administrar:todos";

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/trabajos").WithTags("trabajos");
        g.MapGet("", Listar).WithName("listar_trabajos")
            .WithSummary("Trabajos de la cola, más recientes primero, sin payload.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/resumen", Resumen).WithName("resumen_trabajos")
            .WithSummary("Cuántos trabajos hay en cada estado (mosaicos del tablero).")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/{id:long}/reintentar", Reintentar).WithName("reintentar_trabajo")
            .WithSummary("Vuelve a la cola un trabajo fallido.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/{id:long}/descartar", Descartar).WithName("descartar_trabajo")
            .WithSummary("Da por terminado un trabajo fallido sin ejecutarlo, con motivo.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Ok<PaginaTrabajos>> Listar([AsParameters] ConsultaTrabajos c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Permiso);
        EstadoTrabajo? estado = c.Estado is null ? null
            : EnumBd.TryParse<EstadoTrabajo>(c.Estado, out var e) ? e : throw new Validacion("estado", "Estado de trabajo desconocido");
        _ = Paginacion.Nueva(c.Pagina, c.PorPagina); // #632: 422, como los demás listados
        await using var tx = await pg.Iniciar(s.Ctx, ct);
        var (elementos, total) = await tx.ListarTrabajos(new FiltroTrabajos(estado, c.Tipo), Pagina.Nueva(c.Pagina, c.PorPagina), ct);
        await tx.Confirmar(ct);
        return TypedResults.Ok(new PaginaTrabajos(
            [.. elementos.Select(t => new TrabajoCola(t.Id.Valor, t.Tipo, t.Estado, t.Intentos, t.MaxIntentos, t.EjecutarEn, t.TerminadoEn, t.UltimoError, t.DescartadoEn, t.MotivoDescarte))],
            total));
    }

    private static async Task<Ok<ResumenCola>> Resumen(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Permiso);
        await using var tx = await pg.Iniciar(s.Ctx, ct);
        var conteo = (await tx.ContarTrabajos(ct)).ToDictionary(x => x.Estado, x => x.N);
        await tx.Confirmar(ct);
        long N(EstadoTrabajo e) => conteo.GetValueOrDefault(e);
        return TypedResults.Ok(new ResumenCola(N(EstadoTrabajo.Pendiente), N(EstadoTrabajo.EnCurso), N(EstadoTrabajo.Fallido), N(EstadoTrabajo.Terminado), N(EstadoTrabajo.Descartado)));
    }

    /// <summary>La fila se bloquea antes de validar: si el worker la tiene, se espera y se ve su estado real.</summary>
    private static async Task Aplicar(Sesion s, Pg pg, long id, AccionTrabajo accion, CancellationToken ct)
    {
        var actor = s.Exigir(Permiso);
        await using var tx = await pg.Iniciar(s.Ctx, ct);
        var estado = await tx.TrabajoParaActualizar(new TrabajoId(id), ct) ?? throw new NoEncontrado("trabajo");
        estado.Validar(accion);
        await tx.AplicarTrabajo(new TrabajoId(id), accion, actor.UsuarioId, ct);
        await tx.Confirmar(ct);
    }

    private static async Task<NoContent> Reintentar(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        await Aplicar(s, pg, id, new AccionTrabajo.Reintentar(), ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Descartar(long id, SolicitudDescarte d, Sesion s, Pg pg, CancellationToken ct)
    {
        await Aplicar(s, pg, id, new AccionTrabajo.Descartar(d.Motivo ?? ""), ct);
        return TypedResults.NoContent();
    }
}
