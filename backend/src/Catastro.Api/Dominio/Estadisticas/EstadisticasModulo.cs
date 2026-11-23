using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core.Puertos;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Catastro.Api.Dominio.Estadisticas;

/// <summary>
/// Estadísticas de servicios (RF-EST-01..03): cobertura por colonia, calles con menos servicios y
/// exportación a CSV y PDF. Permiso <c>estadistica:ver:todos</c> (DIR y ANA). Portado de dominio/estadisticas/mod.rs.
/// </summary>
public sealed class EstadisticasModulo : IModulo
{
    private const string Permiso = "estadistica:ver:todos";

    public static void Registrar(IServiceCollection servicios) =>
        // Typst también lo registra Tramites; TryAdd para no depender del orden de los módulos.
        servicios.TryAddSingleton<Typst>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/estadisticas/servicios").WithTags("estadisticas");

        g.MapGet("", Tablero).WithName("estadisticas_servicios")
            .WithSummary("Cobertura de servicios por colonia y calles con menos servicios (RF-EST-01/02).")
            .WithDescription("Sale de la vista materializada: se recalcula de noche y al capturar servicios.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/csv", Csv).WithName("estadisticas_csv")
            .WithSummary("Cobertura por colonia en CSV (RF-EST-03), con el mismo filtro.")
            .Produces<string>(200, "text/csv")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/pdf", Pdf).WithName("estadisticas_pdf")
            .WithSummary("Reporte en PDF (RF-EST-03): mosaicos, cobertura por colonia y calles con menos servicios.")
            .Produces(200, contentType: "application/pdf")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
    }

    private static async Task<Ok<EstadisticasServicios>> Tablero([AsParameters] ConsultaServicios q, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var r = await ServicioEstadisticas.Reporte(pg, s.Ctx, q.Filtro(), ct);
        return TypedResults.Ok(EstadisticasServicios.De(r));
    }

    private static async Task<IResult> Csv([AsParameters] ConsultaServicios q, Sesion s, Pg pg, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var r = await ServicioEstadisticas.Reporte(pg, s.Ctx, q.Filtro(), ct);
        res.Headers.ContentDisposition = "attachment; filename=\"servicios-por-colonia.csv\"";
        // BOM: Excel abre el UTF-8 con acentos.
        return Results.Text("﻿" + ServicioEstadisticas.Csv(r), "text/csv; charset=utf-8");
    }

    private static async Task<IResult> Pdf([AsParameters] ConsultaServicios q, Sesion s, Pg pg, Typst typst, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var filtro = q.Filtro();
        var r = await ServicioEstadisticas.Reporte(pg, s.Ctx, filtro, ct);
        var ahora = reloj.Ahora().ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        // Si Typst falla, la excepción sale como 500 genérico (como `map_err(infra)` en Rust).
        var pdf = await typst.Estadisticas(ServicioEstadisticas.DatosReporte(r, filtro, ahora), ct);
        res.Headers.ContentDisposition = "inline; filename=\"servicios-por-colonia.pdf\"";
        return Results.Bytes(pdf, "application/pdf");
    }
}
