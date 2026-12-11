using System.Globalization;
using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Pagos;
using Catastro.Core.Predios;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Estadisticas;

/// <param name="Zona"><c>urbana</c>, <c>suburbana</c> o <c>rural</c>; sin valor, todas.</param>
/// <param name="Uso"><c>habitacional</c>, <c>comercial</c>, <c>industrial</c> o <c>indefinido</c>; sin valor, todos.</param>
public sealed record ConsultaServicios(
    [property: FromQuery(Name = "zona")] string? Zona,
    [property: FromQuery(Name = "uso")] string? Uso)
{
    /// <summary>Vacío o en blanco = sin filtro; un valor desconocido es 422 en su campo.</summary>
    public FiltroServicios Filtro() => new(
        Leer<TipoZona>(Zona, "zona", "Zona desconocida"),
        Leer<UsoPredio>(Uso, "uso", "Uso desconocido"));

    private static T? Leer<T>(string? valor, string campo, string mensaje) where T : struct, Enum
    {
        var v = valor?.Trim();
        if (string.IsNullOrEmpty(v))
        {
            return null;
        }
        return EnumBd.TryParse<T>(v, out var r) ? r : throw new Validacion(campo, mensaje);
    }
}

/// <summary>Porcentaje de predios con un servicio.</summary>
/// <param name="Servicio">Clave del catálogo (<c>agua_potable</c>…).</param>
public sealed record CoberturaServicio(string Servicio, string Nombre, double Porcentaje);

/// <param name="ColoniaId"><c>colonia_id</c> de la capa <c>colonias</c> de Martin; <c>null</c> = predios sin colonia.</param>
/// <param name="Porcentajes">Porcentajes en el mismo orden que <c>cobertura</c>.</param>
public sealed record ColoniaServicios(long? ColoniaId, string Colonia, long Predios, IReadOnlyList<double> Porcentajes);

/// <param name="Servicios">Servicios que tiene la mayoría de sus predios, de <c>total_servicios</c>.</param>
public sealed record CalleServiciosDto(string Calle, string Colonia, long Predios, long Servicios);

/// <summary>RF-EST-01/02: tablero de servicios con el filtro aplicado.</summary>
/// <param name="Cobertura">Los nueve servicios del catálogo, en orden fijo.</param>
/// <param name="CallesBajoUmbral">Calles con menos de <c>umbral</c> servicios.</param>
/// <param name="Colonias">De mejor a peor cobertura promedio.</param>
/// <param name="Calles">Las 10 calles con menos servicios.</param>
public sealed record EstadisticasServicios(
    long Predios,
    IReadOnlyList<CoberturaServicio> Cobertura,
    int TotalServicios,
    int CallesBajoUmbral,
    long Umbral,
    IReadOnlyList<ColoniaServicios> Colonias,
    IReadOnlyList<CalleServiciosDto> Calles)
{
    /// <summary>Calles en el ranking.</summary>
    public const int Ranking = 10;

    public static EstadisticasServicios De(ReporteServicios r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(
            r.Total.Predios,
            [.. Servicios.Todos.Select(s => new CoberturaServicio(EnumBd.Texto(s), s.Nombre(), r.Total.Porcentaje(s)))],
            Servicios.Todos.Count,
            r.CallesBajoUmbral(),
            Servicios.UmbralCalle,
            [.. r.Colonias.Select(c => new ColoniaServicios(
                c.ColoniaId, c.Colonia, c.Cobertura.Predios, [.. Servicios.Todos.Select(c.Cobertura.Porcentaje)]))],
            [.. r.Calles.Take(Ranking).Select(c => new CalleServiciosDto(c.Calle, c.Colonia, c.Predios, c.Servicios))]);
    }
}

public sealed record ConsultaRecaudacion(
    [property: FromQuery(Name = "desde")] string? Desde,
    [property: FromQuery(Name = "hasta")] string? Hasta)
{
    public PeriodoRecaudacion Periodo(DateOnly hoy)
    {
        var hasta = LeerMes(Hasta, "hasta") ?? new DateOnly(hoy.Year, hoy.Month, 1);
        var desde = LeerMes(Desde, "desde") ?? (hasta.Year == 1 ? DateOnly.MinValue : hasta.AddMonths(-11));
        if (desde > hasta)
        {
            throw new Validacion("hasta", "El mes final debe ser igual o posterior al inicial");
        }
        return new(desde, hasta);
    }

    private static DateOnly? LeerMes(string? valor, string campo) =>
        string.IsNullOrWhiteSpace(valor) ? null
            : DateOnly.TryParseExact(valor.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var mes)
            ? mes : throw new Validacion(campo, "Usa el formato YYYY-MM");

    internal static string Mes(DateOnly fecha) => fecha.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}

public sealed record ConsultaTramites(
    [property: FromQuery(Name = "desde")] string? Desde,
    [property: FromQuery(Name = "hasta")] string? Hasta)
{
    public PeriodoTramites Periodo()
    {
        var desde = LeerFecha(Desde, "desde");
        var hasta = LeerFecha(Hasta, "hasta");
        if (desde > hasta)
        {
            throw new Validacion("hasta", "La fecha final debe ser igual o posterior a la inicial");
        }
        return new(desde, hasta);
    }

    private static DateOnly? LeerFecha(string? valor, string campo) =>
        string.IsNullOrWhiteSpace(valor) ? null
            : DateOnly.TryParseExact(valor.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)
            ? fecha : throw new Validacion(campo, "Usa el formato YYYY-MM-DD");
}

public sealed record ColoniaAdeudo(long? ColoniaId, string Colonia, long PrediosConAdeudo, long PrediosTotales, Dinero MontoAdeudado);

public sealed record EstadisticasAdeudo(
    long PrediosConAdeudo, long PrediosTotales, Dinero MontoAdeudado, IReadOnlyList<ColoniaAdeudo> Colonias)
{
    public static EstadisticasAdeudo De(IReadOnlyList<AdeudoColonia> colonias)
    {
        ArgumentNullException.ThrowIfNull(colonias);
        return new(
            colonias.Sum(c => c.PrediosConAdeudo),
            colonias.Sum(c => c.PrediosTotales),
            Dinero.Sumar(colonias.Select(c => c.MontoAdeudado)),
            [.. colonias.Select(c => new ColoniaAdeudo(c.ColoniaId, c.Colonia, c.PrediosConAdeudo, c.PrediosTotales, c.MontoAdeudado))]);
    }
}

/// <param name="Grupo"><c>al_corriente</c>, <c>vencidos</c>, <c>un_anio</c>, <c>dos_anios</c> o <c>cinco_anios</c>; vacío = todos.</param>
public sealed record ConsultaContribuyentesPredial(
    [property: FromQuery(Name = "grupo")] string? Grupo,
    [property: FromQuery(Name = "pagina")] int? Pagina,
    [property: FromQuery(Name = "por_pagina")] int? PorPagina)
{
    public GrupoAdeudoPredial? GrupoFiltro()
    {
        var v = Grupo?.Trim();
        if (string.IsNullOrEmpty(v))
        {
            return null;
        }
        return EnumBd.TryParse<GrupoAdeudoPredial>(v, out var g)
            ? g
            : throw new Validacion("grupo", "Grupo de adeudo desconocido");
    }

    public Pagina Paginado() => Catastro.Core.Pagina.Nueva(Pagina, PorPagina);
}

public sealed record GrupoContribuyentesPredial(string Grupo, string Etiqueta, long Contribuyentes, long Predios, Dinero MontoAdeudado);

public sealed record ColoniaContribuyentesPredial(long? ColoniaId, string Colonia, long Contribuyentes, long Predios, Dinero MontoAdeudado);

public sealed record ContribuyentePredialDto(
    string Nombre, string Colonia, long Predios, int BimestresAdeudo, int AntiguedadBimestres, string Grupo, string EtiquetaGrupo, Dinero MontoAdeudado);

public sealed record EstadisticasContribuyentesPredial(
    string? Grupo,
    IReadOnlyList<GrupoContribuyentesPredial> Grupos,
    IReadOnlyList<ColoniaContribuyentesPredial> Colonias,
    IReadOnlyList<ContribuyentePredialDto> Elementos,
    long Total)
{
    public static EstadisticasContribuyentesPredial De(ReporteContribuyentesPredial r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(
            r.Grupo is { } g ? EnumBd.Texto(g) : null,
            [.. r.Grupos.Select(x => new GrupoContribuyentesPredial(
                EnumBd.Texto(x.Grupo), x.Grupo.Etiqueta(), x.Contribuyentes, x.Predios, x.MontoAdeudado))],
            [.. r.Colonias.Select(c => new ColoniaContribuyentesPredial(
                c.ColoniaId, c.Colonia, c.Contribuyentes, c.Predios, c.MontoAdeudado))],
            [.. r.Elementos.Select(e => new ContribuyentePredialDto(
                e.Nombre, e.Colonia, e.Predios, e.BimestresAdeudo, e.AntiguedadBimestres,
                EnumBd.Texto(e.Grupo), e.Grupo.Etiqueta(), e.MontoAdeudado))],
            r.Total);
    }
}

public sealed record RecaudacionMetodo(string Metodo, long Pagos, Dinero Monto);

public sealed record RecaudacionMes(string Mes, long Pagos, Dinero Monto, IReadOnlyList<RecaudacionMetodo> Metodos);

public sealed record EstadisticasRecaudacion(
    string Desde, string Hasta, long TotalPagos, Dinero MontoTotal, IReadOnlyList<RecaudacionMes> Meses)
{
    public static EstadisticasRecaudacion De(PeriodoRecaudacion periodo, IReadOnlyList<RecaudacionMesMetodo> filas)
    {
        ArgumentNullException.ThrowIfNull(periodo);
        ArgumentNullException.ThrowIfNull(filas);
        var meses = filas.GroupBy(f => f.Mes).Select(g => new RecaudacionMes(
            ConsultaRecaudacion.Mes(g.Key), g.Sum(f => f.Pagos), Dinero.Sumar(g.Select(f => f.Monto)),
            [.. g.Select(f => new RecaudacionMetodo(f.Metodo.Texto(), f.Pagos, f.Monto))])).ToList();
        return new(ConsultaRecaudacion.Mes(periodo.Desde), ConsultaRecaudacion.Mes(periodo.Hasta),
            meses.Sum(m => m.Pagos), Dinero.Sumar(meses.Select(m => m.Monto)), meses);
    }
}

public sealed record TramitesTipoEstado(string Tipo, string Estado, long Tramites);

public sealed record EstadisticasTramites(
    long TotalTramites, long TerminadosConTiempo, decimal? MedianaDias, decimal? PromedioDias, IReadOnlyList<TramitesTipoEstado> Desglose)
{
    public static EstadisticasTramites De(ReporteTramites reporte)
    {
        ArgumentNullException.ThrowIfNull(reporte);
        return new(reporte.TotalTramites, reporte.TerminadosConTiempo, reporte.MedianaDias, reporte.PromedioDias,
            [.. reporte.Desglose.Select(f => new TramitesTipoEstado(f.Tipo.Texto(), f.Estado.Texto(), f.Tramites))]);
    }
}
