using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core.Puertos;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Catastro.Api.Dominio.Estadisticas;

/// <summary>
/// Estadísticas de servicios, adeudo predial, recaudación y trámites (RF-EST-01..06).
/// Permiso <c>estadistica:ver:todos</c> (DIR).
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
        var estadisticas = api.MapGroup("/estadisticas").WithTags("estadisticas");
        var g = estadisticas.MapGroup("/servicios");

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

        var adeudo = estadisticas.MapGroup("/adeudo");
        adeudo.MapGet("", Adeudo).WithName("estadisticas_adeudo")
            .WithSummary("Adeudo predial por colonia y total (RF-EST-04).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        adeudo.MapGet("/csv", AdeudoCsv).WithName("estadisticas_adeudo_csv")
            .WithSummary("Adeudo predial por colonia en CSV (RF-EST-04).")
            .Produces<string>(200, "text/csv")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        adeudo.MapGet("/pdf", AdeudoPdf).WithName("estadisticas_adeudo_pdf")
            .WithSummary("Adeudo predial por colonia en PDF (RF-EST-03/04).")
            .Produces(200, contentType: "application/pdf")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);

        var contribuyentes = estadisticas.MapGroup("/contribuyentes-predial");
        contribuyentes.MapGet("", ContribuyentesPredial).WithName("estadisticas_contribuyentes_predial")
            .WithSummary("Contribuyentes por estado de pago del predial: al corriente, vencidos, 1, 2 a 4 y 5 años (RF-EST-04, RF-PAG-09).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        contribuyentes.MapGet("/csv", ContribuyentesPredialCsv).WithName("estadisticas_contribuyentes_predial_csv")
            .WithSummary("Lista de contribuyentes por estado de pago del predial en CSV (RF-EST-03/04).")
            .Produces<string>(200, "text/csv")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        contribuyentes.MapGet("/pdf", ContribuyentesPredialPdf).WithName("estadisticas_contribuyentes_predial_pdf")
            .WithSummary("Reporte de contribuyentes por estado de pago del predial en PDF (RF-EST-03/04).")
            .Produces(200, contentType: "application/pdf")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);

        var recaudacion = estadisticas.MapGroup("/recaudacion");
        recaudacion.MapGet("", Recaudacion).WithName("estadisticas_recaudacion")
            .WithSummary("Pagos confirmados por mes y método (RF-EST-05).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        recaudacion.MapGet("/csv", RecaudacionCsv).WithName("estadisticas_recaudacion_csv")
            .WithSummary("Recaudación por mes y método en CSV (RF-EST-05).")
            .Produces<string>(200, "text/csv")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        recaudacion.MapGet("/pdf", RecaudacionPdf).WithName("estadisticas_recaudacion_pdf")
            .WithSummary("Recaudación por mes y método en PDF (RF-EST-03/05).")
            .Produces(200, contentType: "application/pdf")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);

        var tramites = estadisticas.MapGroup("/tramites");
        tramites.MapGet("", ResumenTramites).WithName("estadisticas_tramites")
            .WithSummary("Conteos de trámites por tipo y estado y tiempos de atención (RF-EST-06).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        tramites.MapGet("/csv", TramitesCsv).WithName("estadisticas_tramites_csv")
            .WithSummary("Conteos y tiempos de atención de trámites en CSV (RF-EST-06).")
            .Produces<string>(200, "text/csv")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        tramites.MapGet("/pdf", TramitesPdf).WithName("estadisticas_tramites_pdf")
            .WithSummary("Conteos y tiempos de atención de trámites en PDF (RF-EST-03/06).")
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
        return DescargarCsv(res, "servicios-por-colonia.csv", ServicioEstadisticas.Csv(r));
    }

    private static async Task<IResult> Pdf([AsParameters] ConsultaServicios q, Sesion s, Pg pg, Typst typst, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var filtro = q.Filtro();
        var r = await ServicioEstadisticas.Reporte(pg, s.Ctx, filtro, ct);
        var ahora = reloj.Ahora().ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        // Si Typst falla, la excepción sale como 500 genérico (como `map_err(infra)` en Rust).
        var pdf = await typst.Estadisticas(ServicioEstadisticas.DatosReporte(r, filtro, ahora), ct);
        return MostrarPdf(res, "servicios-por-colonia.pdf", pdf);
    }

    private static async Task<Ok<EstadisticasAdeudo>> Adeudo([AsParameters] ConsultaServicios q, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Permiso);
        return TypedResults.Ok(await ServicioEstadisticas.Adeudo(pg, s.Ctx, q.Filtro(), ct));
    }

    private static async Task<IResult> AdeudoCsv([AsParameters] ConsultaServicios q, Sesion s, Pg pg, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var r = await ServicioEstadisticas.Adeudo(pg, s.Ctx, q.Filtro(), ct);
        return DescargarCsv(res, "adeudo-por-colonia.csv", ServicioEstadisticas.Csv(r));
    }

    private static async Task<IResult> AdeudoPdf(
        [AsParameters] ConsultaServicios q, Sesion s, Pg pg, Typst typst, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var filtro = q.Filtro();
        var r = await ServicioEstadisticas.Adeudo(pg, s.Ctx, filtro, ct);
        var ahora = reloj.Ahora().ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        var pdf = await typst.ReporteEstadisticas(ServicioEstadisticas.DatosReporte(r, filtro, ahora), ct);
        return MostrarPdf(res, "adeudo-por-colonia.pdf", pdf);
    }

    private static async Task<Ok<EstadisticasContribuyentesPredial>> ContribuyentesPredial(
        [AsParameters] ConsultaContribuyentesPredial q, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var r = await ServicioEstadisticas.ContribuyentesPredial(pg, s.Ctx, q.GrupoFiltro(), q.Paginado(), reloj.Hoy(), ct);
        return TypedResults.Ok(r);
    }

    private static async Task<IResult> ContribuyentesPredialCsv(
        [AsParameters] ConsultaContribuyentesPredial q, Sesion s, Pg pg, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var grupo = q.GrupoFiltro();
        var r = await ServicioEstadisticas.ContribuyentesPredial(pg, s.Ctx, grupo, null, reloj.Hoy(), ct);
        var archivo = grupo is { } g ? $"contribuyentes-predial-{Catastro.Core.EnumBd.Texto(g)}.csv" : "contribuyentes-predial.csv";
        return DescargarCsv(res, archivo, ServicioEstadisticas.Csv(r));
    }

    private static async Task<IResult> ContribuyentesPredialPdf(
        [AsParameters] ConsultaContribuyentesPredial q, Sesion s, Pg pg, Typst typst, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var grupo = q.GrupoFiltro();
        var r = await ServicioEstadisticas.ContribuyentesPredial(pg, s.Ctx, grupo, null, reloj.Hoy(), ct);
        var ahora = reloj.Ahora().ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        var pdf = await typst.ReporteEstadisticas(ServicioEstadisticas.DatosReporte(r, grupo, ahora), ct);
        var archivo = grupo is { } g ? $"contribuyentes-predial-{Catastro.Core.EnumBd.Texto(g)}.pdf" : "contribuyentes-predial.pdf";
        return MostrarPdf(res, archivo, pdf);
    }

    private static async Task<Ok<EstadisticasRecaudacion>> Recaudacion(
        [AsParameters] ConsultaRecaudacion q, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Permiso);
        return TypedResults.Ok(await ServicioEstadisticas.Recaudacion(pg, s.Ctx, q.Periodo(reloj.Hoy()), ct));
    }

    private static async Task<IResult> RecaudacionCsv(
        [AsParameters] ConsultaRecaudacion q, Sesion s, Pg pg, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var r = await ServicioEstadisticas.Recaudacion(pg, s.Ctx, q.Periodo(reloj.Hoy()), ct);
        return DescargarCsv(res, "recaudacion.csv", ServicioEstadisticas.Csv(r));
    }

    private static async Task<IResult> RecaudacionPdf(
        [AsParameters] ConsultaRecaudacion q, Sesion s, Pg pg, Typst typst, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var r = await ServicioEstadisticas.Recaudacion(pg, s.Ctx, q.Periodo(reloj.Hoy()), ct);
        var ahora = reloj.Ahora().ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        var pdf = await typst.ReporteEstadisticas(ServicioEstadisticas.DatosReporte(r, ahora), ct);
        return MostrarPdf(res, "recaudacion.pdf", pdf);
    }

    private static async Task<Ok<EstadisticasTramites>> ResumenTramites([AsParameters] ConsultaTramites q, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Permiso);
        return TypedResults.Ok(await ServicioEstadisticas.Tramites(pg, s.Ctx, q.Periodo(), ct));
    }

    private static async Task<IResult> TramitesCsv([AsParameters] ConsultaTramites q, Sesion s, Pg pg, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var r = await ServicioEstadisticas.Tramites(pg, s.Ctx, q.Periodo(), ct);
        return DescargarCsv(res, "tramites.csv", ServicioEstadisticas.Csv(r));
    }

    private static async Task<IResult> TramitesPdf(
        [AsParameters] ConsultaTramites q, Sesion s, Pg pg, Typst typst, IReloj reloj, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Permiso);
        var periodo = q.Periodo();
        var r = await ServicioEstadisticas.Tramites(pg, s.Ctx, periodo, ct);
        var ahora = reloj.Ahora().ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        var pdf = await typst.ReporteEstadisticas(ServicioEstadisticas.DatosReporte(r, periodo, ahora), ct);
        return MostrarPdf(res, "tramites.pdf", pdf);
    }

    private static IResult MostrarPdf(HttpResponse res, string archivo, byte[] pdf)
    {
        res.Headers.ContentDisposition = $"inline; filename=\"{archivo}\"";
        return Results.Bytes(pdf, "application/pdf");
    }

    private static IResult DescargarCsv(HttpResponse res, string archivo, string contenido)
    {
        res.Headers.ContentDisposition = $"attachment; filename=\"{archivo}\"";
        // BOM: Excel abre el UTF-8 con acentos.
        return Results.Text("\uFEFF" + contenido, "text/csv; charset=utf-8");
    }
}
